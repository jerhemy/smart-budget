using SmartBudget.Application.Recurring;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Transactions;

namespace SmartBudget.Application.Services;

/// <summary>A detected series plus whether it will be used in the forecast.</summary>
/// <param name="Series">The series as it is forecast: its amount is the user's override when one is set.</param>
public sealed record RecurringSeriesStatus(RecurringSeries Series, bool IsActive, bool IsIncluded)
{
    /// <summary>Projected only when still active and not excluded by the user.</summary>
    public bool IsForecast => IsActive && IsIncluded;

    /// <summary>The typical amount the detectors found, before any override.</summary>
    public long DetectedAmountCents { get; init; } = Series.AmountCents;

    /// <summary>The user set the amount future occurrences are forecast at.</summary>
    public bool IsAmountOverridden { get; init; }
}

/// <param name="DataHorizon">Date of the last imported transaction; forecasting starts the day after. Null for an empty account.</param>
public sealed record RecurringSnapshot(long AccountId, DateOnly? DataHorizon, IReadOnlyList<RecurringSeriesStatus> Series)
{
    public static RecurringSnapshot Empty(long accountId) => new(accountId, null, []);
}

/// <summary>Runs recurring detection for an account and turns it into projected (future) transactions.</summary>
public sealed class RecurringService(ITransactionRepository transactions, IRecurringPreferencesRepository preferences)
{
    /// <summary><see cref="TransactionRow.Source"/> value used for projected rows.</summary>
    public const string ProjectedSource = "Projected";

    /// <summary>How much history before the last statement date the detectors look at (same as the WinForms app).</summary>
    public const int LookbackMonths = 18;

    /// <summary>How far past the last statement date we are willing to project.</summary>
    public const int MaxForecastMonths = 12;

    public async Task<RecurringSnapshot> GetSnapshotAsync(long accountId, CancellationToken ct)
    {
        var horizon = await transactions.GetLastPostedDateAsync(accountId, ct);
        if (horizon is null) return RecurringSnapshot.Empty(accountId);

        var rows = await transactions.GetForRangeAsync(
            accountId, horizon.Value.AddMonths(-LookbackMonths), horizon.Value.AddDays(1), ct);

        var history = rows
            .Select(r => new AutoPayTxn(r.Id, accountId, r.Date, r.Description ?? string.Empty, r.AmountCents, r.Memo ?? string.Empty))
            .ToArray();

        var excluded = await preferences.GetExcludedKeysAsync(accountId, ct);
        var overrides = await preferences.GetAmountOverridesAsync(accountId, ct);

        var series = RecurringForecaster.Detect(history)
            .Select(s =>
            {
                var overridden = overrides.TryGetValue(s.Key, out var amount);
                return new RecurringSeriesStatus(
                    overridden ? s with { AmountCents = amount } : s,
                    RecurringForecaster.IsActive(s, horizon.Value),
                    !excluded.Contains(s.Key))
                {
                    DetectedAmountCents = s.AmountCents,
                    IsAmountOverridden = overridden,
                };
            })
            .ToArray();

        return new RecurringSnapshot(accountId, horizon, series);
    }

    public Task SetIncludedAsync(long accountId, string seriesKey, bool included, CancellationToken ct) =>
        preferences.SetIncludedAsync(accountId, seriesKey, included, ct);

    /// <summary>
    /// Forecast future occurrences of a series at <paramref name="amountCents"/> (signed: charges negative) instead of
    /// the detected amount, or pass <c>null</c> to go back to the detected amount. Imported history is not changed.
    /// </summary>
    public Task SetAmountOverrideAsync(long accountId, string seriesKey, long? amountCents, CancellationToken ct) =>
        preferences.SetAmountOverrideAsync(accountId, seriesKey, amountCents, ct);

    /// <summary>
    /// Projected rows for [<paramref name="startInclusive"/>, <paramref name="endExclusive"/>). Only dates after the
    /// last imported transaction are projected, so real statement data is never double-counted.
    /// </summary>
    public async Task<IReadOnlyList<TransactionRow>> ProjectAsync(
        long accountId, DateOnly startInclusive, DateOnly endExclusive, CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(accountId, ct);
        return Project(snapshot, startInclusive, endExclusive);
    }

    public static IReadOnlyList<TransactionRow> Project(RecurringSnapshot snapshot, DateOnly startInclusive, DateOnly endExclusive)
    {
        return Occurrences(snapshot, startInclusive, endExclusive)
            .Select(x => new TransactionRow(
                // Synthetic negative id: unique per (series, date) and never collides with real rows.
                Id: -((long)x.Occurrence.Date.DayNumber * 1000 + x.Index + 1),
                Date: x.Occurrence.Date,
                Description: x.Occurrence.Series.Name,
                Memo: $"Projected · {x.Occurrence.Series.Cadence}",
                AmountCents: x.Occurrence.AmountCents,
                Source: ProjectedSource))
            .OrderBy(r => r.Date).ThenBy(r => r.AmountCents)
            .ToArray();
    }

    /// <summary>Same occurrences as <see cref="Project"/>, each with the series it came from.</summary>
    public static IReadOnlyList<ProjectedOccurrence> ProjectOccurrences(RecurringSnapshot snapshot, DateOnly startInclusive, DateOnly endExclusive) =>
        Occurrences(snapshot, startInclusive, endExclusive)
            .Select(x => x.Occurrence)
            .OrderBy(o => o.Date).ThenBy(o => o.AmountCents)
            .ToArray();

    private static IEnumerable<(int Index, ProjectedOccurrence Occurrence)> Occurrences(
        RecurringSnapshot snapshot, DateOnly startInclusive, DateOnly endExclusive)
    {
        if (snapshot.DataHorizon is not { } horizon) yield break;

        var cap = horizon.AddMonths(MaxForecastMonths).AddDays(1);
        if (endExclusive > cap) endExclusive = cap;
        if (endExclusive <= startInclusive) yield break;

        for (var i = 0; i < snapshot.Series.Count; i++)
        {
            var status = snapshot.Series[i];
            if (!status.IsForecast) continue;

            foreach (var occ in RecurringForecaster.Project(status.Series, horizon, endExclusive))
                if (occ.Date >= startInclusive) yield return (i, occ);
        }
    }
}
