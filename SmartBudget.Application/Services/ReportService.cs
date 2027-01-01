using SmartBudget.Application.Reports;

namespace SmartBudget.Application.Services;

/// <summary>Income and spending over a longer period, across all accounts.</summary>
public sealed class ReportService(CategoryService categories)
{
    /// <summary>Extra days loaded on each side so a transfer straddling the edge of the period is still matched.</summary>
    private const int TransferPaddingDays = 7;

    public async Task<ReportSnapshot> GetAsync(ReportRange range, DateOnly today, CancellationToken ct)
    {
        // Like the dashboard, a report ends with the newest month there are statements for;
        // calendar-year ranges still follow today's year.
        var period = ReportPeriod.For(range, await categories.GetLatestStatementDateAsync(ct), today);

        var ledger = await categories.LoadLedgerAsync(
            period.PreviousStart.AddDays(-TransferPaddingDays),
            period.End.AddDays(1 + TransferPaddingDays),
            ct);

        return ReportBuilder.Build(ledger.Transactions, period, ledger.LatestDate);
    }
}
