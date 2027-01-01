using System.Globalization;
using System.Text;
using SmartBudget.Application.Dashboard;

namespace SmartBudget.Application.Reports;

public enum ReportRange
{
    Last3Months,
    Last6Months,
    Last12Months,
    YearToDate,
    LastYear,
}

/// <summary>
/// The whole months a report covers, and the period it is compared with.
/// </summary>
/// <param name="Start">First day of the first month.</param>
/// <param name="End">Last day of the last month (inclusive).</param>
/// <param name="PreviousStart">First day of the comparison period.</param>
/// <param name="PreviousEnd">Last day of the comparison period (inclusive).</param>
public sealed record ReportPeriod(DateOnly Start, DateOnly End, DateOnly PreviousStart, DateOnly PreviousEnd)
{
    public int Months => (End.Year - Start.Year) * 12 + End.Month - Start.Month + 1;

    /// <summary>
    /// "Last N months" ends with the month of <paramref name="reference"/> (the newest statement) and is compared
    /// with the N months before it. A year is compared with the same months of the year before.
    /// </summary>
    public static ReportPeriod For(ReportRange range, DateOnly reference)
    {
        var month = new DateOnly(reference.Year, reference.Month, 1);
        switch (range)
        {
            case ReportRange.YearToDate:
            {
                var start = new DateOnly(month.Year, 1, 1);
                return new(start, EndOf(month), start.AddYears(-1), EndOf(month.AddYears(-1)));
            }
            case ReportRange.LastYear:
            {
                var start = new DateOnly(month.Year - 1, 1, 1);
                return new(start, new DateOnly(start.Year, 12, 31), start.AddYears(-1), new DateOnly(start.Year - 1, 12, 31));
            }
            default:
            {
                var months = range switch
                {
                    ReportRange.Last3Months => 3,
                    ReportRange.Last6Months => 6,
                    _ => 12,
                };
                var start = month.AddMonths(-(months - 1));
                return new(start, EndOf(month), start.AddMonths(-months), start.AddDays(-1));
            }
        }
    }

    /// <summary>
    /// The period to report on <paramref name="today"/>, given the newest statement date. "Last N months" follows
    /// the statements, but "This year" and "Last year" are calendar years and follow the clock: once the year
    /// turns, they move on even if no statement for the new year has been imported yet.
    /// </summary>
    public static ReportPeriod For(ReportRange range, DateOnly? latestStatement, DateOnly today)
    {
        var reference = latestStatement is { } latest && latest < today ? latest : today;
        var isCalendarYear = range is ReportRange.YearToDate or ReportRange.LastYear;
        return For(range, isCalendarYear && reference.Year != today.Year ? today : reference);
    }

    private static DateOnly EndOf(DateOnly month) => month.AddMonths(1).AddDays(-1);
}

/// <param name="CategoryId">Null for uncategorised spending.</param>
/// <param name="MonthlyCents">Spending per month of the period, oldest first.</param>
public sealed record CategoryReportRow(
    long? CategoryId,
    string Name,
    string GroupName,
    long TotalCents,
    long PreviousCents,
    int Count,
    IReadOnlyList<long> MonthlyCents);

public sealed record GroupReportRow(string Name, long TotalCents, long PreviousCents);

/// <param name="Name">The payer as it appears on statements.</param>
public sealed record IncomeSourceRow(string Name, string CategoryName, long TotalCents, long PreviousCents, int Count);

/// <param name="AsOf">Newest statement date across all accounts.</param>
/// <param name="CanCompare">False when the comparison period has no data, or data for only part of it.</param>
/// <param name="Transactions">Every transaction in the period, newest first (for export).</param>
public sealed record ReportSnapshot(
    ReportPeriod Period,
    DateOnly? AsOf,
    PeriodSummary Current,
    PeriodSummary Previous,
    bool CanCompare,
    IReadOnlyList<MonthCashFlow> Months,
    IReadOnlyList<GroupReportRow> Groups,
    IReadOnlyList<CategoryReportRow> Categories,
    IReadOnlyList<IncomeSourceRow> IncomeSources,
    IReadOnlyList<MerchantSpend> Merchants,
    IReadOnlyList<LedgerTxn> LargestExpenses,
    IReadOnlyList<LedgerTxn> Transactions,
    int TransfersExcluded)
{
    public bool HasData => Transactions.Count > 0;

    /// <summary>Months of the period with any income or spending.</summary>
    public int MonthsWithData => Months.Count(m => m.IncomeCents != 0 || m.SpendingCents != 0);

    /// <summary>Spending per month with data (0 when there is none).</summary>
    public long AverageMonthlySpendingCents => MonthsWithData == 0 ? 0 : Current.SpendingCents / MonthsWithData;

    /// <summary>The period's last month is not over yet as far as the statements go.</summary>
    public bool IsLastMonthInProgress => AsOf is { } d && d >= Period.Start && d < Period.End;
}

public static class ReportBuilder
{
    public const int TopMerchants = 10;
    public const int TopExpenses = 10;

    /// <param name="ledger">Transactions covering at least the period and its comparison period, with categories
    /// applied and transfers marked.</param>
    public static ReportSnapshot Build(IReadOnlyList<LedgerTxn> ledger, ReportPeriod period, DateOnly? asOf)
    {
        bool InPeriod(LedgerTxn t) => t.Date >= period.Start && t.Date <= period.End;
        bool InPrevious(LedgerTxn t) => t.Date >= period.PreviousStart && t.Date <= period.PreviousEnd;

        var current = ledger.Where(InPeriod).ToArray();
        var previous = ledger.Where(InPrevious).ToArray();
        var months = LedgerAnalytics.MonthlyCashFlow(current, period.End, period.Months);

        // Comparing with a period the statements only partly cover would show growth that is really missing data.
        var canCompare = previous.Length > 0
            && ledger.Min(t => t.Date) < period.PreviousStart.AddMonths(1);

        var byCategory = LedgerAnalytics.SpendingByCategory(ledger, period.Start, period.End, period.PreviousStart, period.PreviousEnd);
        var categories = byCategory.Select(c => new CategoryReportRow(
                c.CategoryId, c.Name, c.GroupName, c.SpendingCents, c.PreviousSpendingCents, c.Count,
                MonthlySpending(current.Where(t => t.Category?.Id == c.CategoryId), period)))
            .ToArray();

        var groups = categories
            .GroupBy(c => string.IsNullOrEmpty(c.GroupName) ? "Uncategorized" : c.GroupName)
            .Select(g => new GroupReportRow(g.Key, g.Sum(c => c.TotalCents), g.Sum(c => c.PreviousCents)))
            .OrderByDescending(g => g.TotalCents)
            .ToArray();

        return new ReportSnapshot(
            period,
            asOf,
            LedgerAnalytics.Summarize(current, period.Start, period.End),
            LedgerAnalytics.Summarize(previous, period.PreviousStart, period.PreviousEnd),
            canCompare,
            months,
            groups,
            categories,
            IncomeSources(current, previous),
            LedgerAnalytics.TopMerchants(ledger, period.Start, period.End, period.PreviousStart, period.PreviousEnd, TopMerchants),
            current.Where(t => t.SpendingCents > 0).OrderByDescending(t => t.SpendingCents).ThenByDescending(t => t.Date).Take(TopExpenses).ToArray(),
            current.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).ToArray(),
            current.Count(t => t.IsTransfer));
    }

    private static long[] MonthlySpending(IEnumerable<LedgerTxn> txns, ReportPeriod period)
    {
        var result = new long[period.Months];
        foreach (var t in txns)
            result[(t.Date.Year - period.Start.Year) * 12 + t.Date.Month - period.Start.Month] += t.SpendingCents;
        return result;
    }

    private static IncomeSourceRow[] IncomeSources(IReadOnlyList<LedgerTxn> current, IReadOnlyList<LedgerTxn> previous)
    {
        var before = previous.Where(t => t.IncomeCents != 0)
            .GroupBy(t => LedgerAnalytics.MerchantKey(t.Description))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.IncomeCents));

        return current.Where(t => t.IncomeCents != 0)
            .GroupBy(t => LedgerAnalytics.MerchantKey(t.Description))
            .Select(g => new IncomeSourceRow(
                g.GroupBy(t => t.Description.Trim(), StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .First().Key,
                g.Select(t => t.Category?.Name).FirstOrDefault(n => n is not null) ?? "Uncategorized deposit",
                g.Sum(t => t.IncomeCents),
                before.GetValueOrDefault(g.Key),
                g.Count()))
            .Where(s => s.TotalCents > 0)
            .OrderByDescending(s => s.TotalCents)
            .ToArray();
    }
}

/// <summary>Transactions as a spreadsheet-friendly CSV file.</summary>
public static class ReportCsv
{
    public static string Write(IEnumerable<LedgerTxn> transactions)
    {
        var sb = new StringBuilder();
        sb.Append("Date,Account,Description,Amount,Type,Category group,Category\r\n");
        foreach (var t in transactions)
        {
            sb.Append(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                .Append(Text(t.AccountName)).Append(',')
                .Append(Text(t.Description)).Append(',')
                .Append((t.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                .Append(TypeOf(t)).Append(',')
                .Append(Text(t.Category?.GroupName ?? "")).Append(',')
                .Append(Text(t.Category?.Name ?? ""))
                .Append("\r\n");
        }
        return sb.ToString();
    }

    private static string TypeOf(LedgerTxn t) =>
        t.IsExcluded ? "Transfer" : t.IncomeCents != 0 ? "Income" : t.SpendingCents != 0 ? "Spending" : "Other";

    /// <summary>
    /// Quotes when needed, and stops a spreadsheet from running a bank description as a formula: text starting
    /// with =, +, - or @ gets a leading apostrophe.
    /// </summary>
    private static string Text(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
