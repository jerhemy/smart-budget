using System.Globalization;

namespace SmartBudget.Application.Recurring;

/// <summary>
/// Pure functions: run the ported detectors over a transaction history, merge their output into
/// <see cref="RecurringSeries"/>, and project series forward in time. No I/O, so it is unit-testable.
/// </summary>
public static class RecurringForecaster
{
    public const int DefaultMinOccurrences = 4;
    public const double DefaultMinConfidence = 0.75;

    /// <summary>Detect recurring bills (monthly) and income (weekly … monthly) in <paramref name="history"/>.</summary>
    public static IReadOnlyList<RecurringSeries> Detect(
        IReadOnlyList<AutoPayTxn> history,
        int minOccurrences = DefaultMinOccurrences,
        double minConfidence = DefaultMinConfidence)
    {
        if (history.Count == 0) return [];

        var byId = history.ToDictionary(t => t.Id);
        var candidates = new List<RecurringSeries>();

        foreach (var a in AutoPayDetector.DetectMonthlyAutoPays(history, minOccurrences, minConfidence))
        {
            var ids = a.TransactionIds ?? [];
            var kind = a.AvgAmountCents < 0 ? RecurringKind.Bill : RecurringKind.Income;
            candidates.Add(new RecurringSeries(
                Key: $"{(kind == RecurringKind.Bill ? "bill" : "income")}:{a.SeriesKey}",
                Name: a.DisplayName,
                Kind: kind,
                Cadence: RecurringCadence.Monthly,
                AmountCents: a.AvgAmountCents,
                Confidence: a.Confidence,
                Count: a.Count,
                FirstSeen: a.FirstSeen,
                LastSeen: a.LastSeen,
                DaysOfMonth: [a.DueDayOfMonth],
                TransactionIds: ids,
                Explanation: a.Explanation?.HumanReadable ?? string.Empty));
        }

        foreach (var d in RecurringDepositDetector.Detect(history, minOccurrences, minConfidence))
        {
            var ids = d.TransactionIds ?? [];
            var txns = ids.Where(byId.ContainsKey).Select(id => byId[id]).OrderBy(t => t.Date).ToArray();
            if (txns.Length == 0) continue;

            var cadence = ParseCadence(d.Cadence);
            var amount = TypicalRecentAmount(txns);
            candidates.Add(new RecurringSeries(
                Key: $"income:{d.SeriesKey}",
                Name: d.DisplayName,
                Kind: RecurringKind.Income,
                Cadence: cadence,
                AmountCents: amount,
                Confidence: d.Confidence,
                Count: d.Count,
                FirstSeen: d.FirstSeen,
                LastSeen: d.LastSeen,
                DaysOfMonth: NominalDaysOfMonth(cadence, txns),
                TransactionIds: ids,
                Explanation: DepositExplanation(d, cadence, txns, amount)));
        }

        // Both detectors can claim the same transactions (e.g. a monthly paycheck). Keep the stronger one.
        var kept = new List<RecurringSeries>();
        foreach (var s in candidates.OrderByDescending(c => c.Confidence).ThenByDescending(c => c.Count))
        {
            if (kept.Any(k => Overlaps(k, s))) continue;
            kept.Add(s);
        }

        // Payment streams fill the gaps: several payments a month to one payee, and payees that were renamed.
        foreach (var b in BillStreamDetector.Detect(history, minOccurrences))
        {
            var txns = b.TransactionIds.Select(id => byId[id]).ToArray();
            var stream = new RecurringSeries(
                Key: $"bill:stream:{b.Key}",
                Name: b.DisplayName,
                Kind: RecurringKind.Bill,
                Cadence: RecurringCadence.Monthly,
                AmountCents: b.AmountCents,
                Confidence: b.Confidence,
                Count: txns.Length,
                FirstSeen: b.FirstSeen,
                LastSeen: b.LastSeen,
                DaysOfMonth: [b.NominalDayOfMonth],
                TransactionIds: b.TransactionIds,
                Explanation: BillStreamDetector.Explain(b, txns));

            var overlapping = kept.Where(k => Overlaps(k, stream)).ToArray();
            if (overlapping.Length == 0)
            {
                kept.Add(stream);
            }
            else if (overlapping.Length == 1 && Extends(stream, overlapping[0]))
            {
                // Same series seen further (e.g. across a rename): take the longer history but keep the old key,
                // so an include/exclude choice the user already made still applies.
                kept[kept.IndexOf(overlapping[0])] = stream with { Key = overlapping[0].Key };
            }
        }

        return kept
            .OrderBy(s => s.Kind)
            .ThenByDescending(s => Math.Abs(s.MonthlyEquivalent))
            .ToArray();
    }

    /// <summary>
    /// A series is still active if it was seen within ~1.5 periods of the end of the imported data.
    /// Older series (cancelled subscriptions, a previous job) are not projected.
    /// </summary>
    public static bool IsActive(RecurringSeries series, DateOnly dataHorizon)
    {
        var grace = Math.Max((int)Math.Ceiling(series.PeriodDays * 1.5), 10);
        return series.LastSeen.DayNumber >= dataHorizon.DayNumber - grace;
    }

    /// <summary>
    /// Occurrences of <paramref name="series"/> strictly after <paramref name="afterExclusive"/>
    /// (normally the last imported transaction date) and before <paramref name="endExclusive"/>.
    /// </summary>
    public static IEnumerable<ProjectedOccurrence> Project(RecurringSeries series, DateOnly afterExclusive, DateOnly endExclusive)
    {
        // The first projected occurrence must be at least half a period after the last real one,
        // so a payment that already posted this cycle is not projected again.
        var earliest = series.LastSeen.AddDays(Math.Max(series.PeriodDays / 2, 3));

        foreach (var date in CandidateDates(series, endExclusive))
        {
            if (date >= endExclusive) yield break;
            if (date <= afterExclusive || date < earliest) continue;
            yield return new ProjectedOccurrence(series, date);
        }
    }

    private static IEnumerable<DateOnly> CandidateDates(RecurringSeries s, DateOnly endExclusive)
    {
        switch (s.Cadence)
        {
            case RecurringCadence.Monthly:
            case RecurringCadence.SemiMonthly:
            {
                var days = s.DaysOfMonth.Count > 0 ? s.DaysOfMonth.OrderBy(d => d).ToArray() : [s.LastSeen.Day];
                var month = new DateOnly(s.LastSeen.Year, s.LastSeen.Month, 1);
                while (month < endExclusive)
                {
                    foreach (var dom in days)
                    {
                        yield return s.Kind == RecurringKind.Bill
                            ? BillPostingDate(month.Year, month.Month, dom)
                            : IncomePostingDate(month.Year, month.Month, dom);
                    }
                    month = month.AddMonths(1);
                }
                break;
            }
            default:
            {
                var date = s.LastSeen;
                while (date < endExclusive)
                {
                    date = date.AddDays(s.PeriodDays);
                    yield return date;
                }
                break;
            }
        }
    }

    /// <summary>
    /// Same posting model the AutoPayDetector used to infer the due day: weekend due dates are processed
    /// the next business day and show up on the statement one day later.
    /// </summary>
    public static DateOnly BillPostingDate(int year, int month, int nominalDom)
    {
        var due = new DateOnly(year, month, Math.Min(nominalDom, DateTime.DaysInMonth(year, month)));
        var processing = due.DayOfWeek switch
        {
            DayOfWeek.Saturday => due.AddDays(2),
            DayOfWeek.Sunday => due.AddDays(1),
            _ => due,
        };
        return processing.AddDays(1);
    }

    /// <summary>Payroll convention: a pay date on a weekend is paid the previous Friday.</summary>
    public static DateOnly IncomePostingDate(int year, int month, int nominalDom)
    {
        var date = new DateOnly(year, month, Math.Min(nominalDom, DateTime.DaysInMonth(year, month)));
        return date.DayOfWeek switch
        {
            DayOfWeek.Saturday => date.AddDays(-1),
            DayOfWeek.Sunday => date.AddDays(-2),
            _ => date,
        };
    }

    private static RecurringCadence ParseCadence(string cadence) =>
        Enum.TryParse<RecurringCadence>(cadence, ignoreCase: true, out var c) ? c : RecurringCadence.Monthly;

    private static bool Overlaps(RecurringSeries a, RecurringSeries b)
    {
        if (a.TransactionIds.Count == 0 || b.TransactionIds.Count == 0) return false;
        var shared = a.TransactionIds.Intersect(b.TransactionIds).Count();
        return shared >= Math.Min(a.TransactionIds.Count, b.TransactionIds.Count) / 2.0;
    }

    /// <summary><paramref name="longer"/> holds (nearly) all of <paramref name="shorter"/>'s transactions and more after it.</summary>
    private static bool Extends(RecurringSeries longer, RecurringSeries shorter) =>
        longer.Kind == shorter.Kind
        && longer.LastSeen > shorter.LastSeen
        && longer.TransactionIds.Intersect(shorter.TransactionIds).Count() >= shorter.TransactionIds.Count * 0.9;

    /// <summary>Median of the last (up to) six amounts, so a raise is picked up quickly.</summary>
    private static long TypicalRecentAmount(AutoPayTxn[] txnsAsc)
    {
        var recent = txnsAsc.TakeLast(6).Select(t => t.AmountCents).OrderBy(a => a).ToArray();
        var mid = recent.Length / 2;
        return recent.Length % 2 == 1 ? recent[mid] : (recent[mid - 1] + recent[mid]) / 2;
    }

    private static IReadOnlyList<int> NominalDaysOfMonth(RecurringCadence cadence, AutoPayTxn[] txns)
    {
        var doms = txns.Select(t => t.Date.Day).ToArray();
        switch (cadence)
        {
            case RecurringCadence.Monthly:
                return [MedianInt(doms)];
            case RecurringCadence.SemiMonthly:
            {
                // Two pay windows: early (1–10), mid (11–20), late (21–31). Use the two busiest.
                var windows = doms
                    .GroupBy(d => d <= 10 ? 0 : d <= 20 ? 1 : 2)
                    .OrderByDescending(g => g.Count())
                    .Take(2)
                    .Select(g => MedianInt(g.ToArray()))
                    .OrderBy(d => d)
                    .ToArray();
                return windows.Length == 2 ? windows : [1, 15];
            }
            default:
                return [];
        }
    }

    private static int MedianInt(int[] values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted.Length == 0 ? 1 : sorted[sorted.Length / 2];
    }

    private static string DepositExplanation(DetectedRecurringDeposit d, RecurringCadence cadence, AutoPayTxn[] txns, long typical)
    {
        var gaps = txns.Zip(txns.Skip(1), (a, b) => b.Date.DayNumber - a.Date.DayNumber).ToArray();
        var gapsPreview = gaps.Length <= 8 ? string.Join(", ", gaps) : string.Join(", ", gaps.Take(8)) + ", …";
        var c = CultureInfo.CurrentCulture;
        return $"""
            Why this is flagged as recurring income:

            • Occurrences: {d.Count} deposits ({d.FirstSeen:yyyy-MM-dd} → {d.LastSeen:yyyy-MM-dd})
            • Best-fitting cadence: {cadence}. Gaps (days): {gapsPreview}
            • Typical amount (median of the last 6): {(typical / 100m).ToString("C", c)}; average {(d.AvgAmountCents / 100m).ToString("C", c)}
            → Final confidence: {d.Confidence:0.000}
            """;
    }
}
