namespace SmartBudget.Application.Recurring;

public enum RecurringKind
{
    Bill,
    Income,
}

public enum RecurringCadence
{
    Weekly,
    Biweekly,
    Every3Weeks,
    Every4Weeks,
    SemiMonthly,
    Monthly,
}

/// <summary>
/// A recurring charge or deposit found by the detectors, normalised so it can be projected forward.
/// </summary>
/// <param name="Key">Stable-ish identity used to remember the user's include/exclude choice.</param>
/// <param name="AmountCents">Typical signed amount (charges negative, deposits positive).</param>
/// <param name="DaysOfMonth">Nominal posting day(s) for Monthly (1 value) and SemiMonthly (2 values); empty otherwise.</param>
public sealed record RecurringSeries(
    string Key,
    string Name,
    RecurringKind Kind,
    RecurringCadence Cadence,
    long AmountCents,
    double Confidence,
    int Count,
    DateOnly FirstSeen,
    DateOnly LastSeen,
    IReadOnlyList<int> DaysOfMonth,
    IReadOnlyList<long> TransactionIds,
    string Explanation)
{
    /// <summary>Approximate days between occurrences.</summary>
    public int PeriodDays => Cadence switch
    {
        RecurringCadence.Weekly => 7,
        RecurringCadence.Biweekly => 14,
        RecurringCadence.Every3Weeks => 21,
        RecurringCadence.Every4Weeks => 28,
        RecurringCadence.SemiMonthly => 15,
        _ => 30,
    };

    /// <summary>Amount normalised to a per-month figure, for summaries.</summary>
    public decimal MonthlyEquivalent => Cadence switch
    {
        RecurringCadence.Monthly => AmountCents / 100m,
        RecurringCadence.SemiMonthly => AmountCents * 2 / 100m,
        _ => Math.Round(AmountCents / 100m * 365.25m / 12m / PeriodDays, 2),
    };
}

/// <summary>One projected (future) occurrence of a series.</summary>
public sealed record ProjectedOccurrence(RecurringSeries Series, DateOnly Date)
{
    public long AmountCents => Series.AmountCents;
}
