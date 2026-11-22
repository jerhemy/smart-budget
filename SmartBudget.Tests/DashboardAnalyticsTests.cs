using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Services;

namespace SmartBudget.Tests;

public class DashboardAnalyticsTests
{
    private static long _id;

    private static LedgerTxn T(long account, DateOnly date, string desc, decimal amount) =>
        new(++_id, account, $"Account {account}", date, desc, (long)(amount * 100), "Qfx");

    [Fact]
    public void Matches_transfers_between_own_accounts_only()
    {
        var d = new DateOnly(2025, 6, 10);
        var txns = new[]
        {
            T(1, d, "TRANSFER TO SAVINGS", -500m),
            T(2, d.AddDays(1), "TRANSFER FROM CHECKING", 500m),   // matches (other account, 1 day)
            T(1, d, "REFUND", 500m),                              // same account: not a transfer
            T(1, d, "COFFEE", -500m),                             // no deposit left in another account
            T(3, d.AddDays(10), "LATE DEPOSIT", 500m),            // too far apart
        };

        var marked = LedgerAnalytics.MarkTransfers(txns);

        Assert.Equal([true, true, false, false, false], marked.Select(t => t.IsTransfer));
    }

    [Fact]
    public void Summaries_and_cash_flow_ignore_transfers()
    {
        var txns = LedgerAnalytics.MarkTransfers(
        [
            T(1, new(2025, 5, 1), "PAYROLL", 3000m),
            T(1, new(2025, 5, 3), "RENT", -1200m),
            T(1, new(2025, 5, 4), "TO SAVINGS", -800m),
            T(2, new(2025, 5, 4), "FROM CHECKING", 800m),
            T(1, new(2025, 6, 2), "GROCERY", -150m),
        ]);

        var may = LedgerAnalytics.Summarize(txns, new(2025, 5, 1), new(2025, 5, 31));
        Assert.Equal((300000L, 120000L, 180000L), (may.IncomeCents, may.SpendingCents, may.NetCents));
        Assert.Equal(0.6, may.SavingsRate);

        var flow = LedgerAnalytics.MonthlyCashFlow(txns, new DateOnly(2025, 6, 15), 3);
        Assert.Equal([new DateOnly(2025, 4, 1), new DateOnly(2025, 5, 1), new DateOnly(2025, 6, 1)], flow.Select(f => f.Month));
        Assert.Equal([0L, 300000L, 0L], flow.Select(f => f.IncomeCents));
        Assert.Equal([0L, 120000L, 15000L], flow.Select(f => f.SpendingCents));
    }

    [Theory]
    [InlineData("AMAZON MKTPL*2K41ZX", "AMAZON MKTPL")]
    [InlineData("POS PURCHASE SAFEWAY #1234", "SAFEWAY")]
    [InlineData("XY Credit Card AUTO PAY", "XY")]
    public void Merchant_key_groups_noisy_descriptions(string description, string expected)
    {
        Assert.Equal(expected, LedgerAnalytics.MerchantKey(description));
    }

    [Fact]
    public void Top_merchants_rank_by_spending_and_compare_with_previous_period()
    {
        var txns = new[]
        {
            T(1, new(2025, 6, 2), "AMAZON MKTPL*AA11", -40m),
            T(1, new(2025, 6, 9), "AMAZON MKTPL*BB22", -60m),
            T(1, new(2025, 6, 5), "SAFEWAY #12", -80m),
            T(1, new(2025, 5, 5), "AMAZON MKTPL*CC33", -50m),
            T(1, new(2025, 6, 1), "PAYROLL", 2000m),
        };

        var top = LedgerAnalytics.TopMerchants(txns, new(2025, 6, 1), new(2025, 6, 30), new(2025, 5, 1), new(2025, 5, 31));

        Assert.Equal(["AMAZON MKTPL", "SAFEWAY"], top.Select(m => m.Key));
        Assert.Equal((10000L, 5000L, 2), (top[0].SpendingCents, top[0].PreviousSpendingCents, top[0].Count));
    }

    [Theory]
    [InlineData("EXAMPLE EPAYMENT ACH PMT", true)]
    [InlineData("EXAMPLE CREDIT CRD AUTOPAY", true)]
    [InlineData("EXAMPLE INSURANCE debitpmt", false)]
    [InlineData("EXAMPLE FINANCE PAYMENTS", true)]
    [InlineData("BEST BUY 00123", false)]
    public void Bill_payments_are_recognised_by_whole_words(string description, bool expected)
    {
        Assert.Equal(expected, DashboardService.IsBillPayment(description));
    }

    [Fact]
    public void Insights_flag_overdraft_stale_statements_and_spending_spike_in_severity_order()
    {
        var today = new DateOnly(2025, 6, 20);
        var daily = Enumerable.Range(0, 91).Select(i => 50_000L - i * 2_000L).ToArray(); // negative from day 26
        var accounts = new[]
        {
            new AccountOverview(1, "Checking", 50_000, 0, new DateOnly(2025, 6, 18), [50_000]),
            new AccountOverview(2, "Savings", 10_000, 0, new DateOnly(2025, 3, 31), [10_000]),
        };

        var insights = DashboardService.BuildInsights(
            today,
            referenceDate: new DateOnly(2025, 6, 18),
            accounts,
            new ForecastSummary(daily, 3, new DateOnly(2025, 3, 31)),
            thisPeriod: new PeriodSummary(new(2025, 6, 1), new(2025, 6, 18), 200_000, 260_000),
            prevPeriod: new PeriodSummary(new(2025, 5, 1), new(2025, 5, 18), 200_000, 180_000),
            averageSpendingCents: 180_000,
            ledger: [],
            recurringByAccount: [("Checking", RecurringSnapshot.Empty(1))]);

        Assert.Equal(InsightSeverity.Critical, insights[0].Severity);
        Assert.Contains("negative in 26 days", insights[0].Title);
        Assert.Contains(insights, i => i.Action == InsightAction.Import && i.Title.StartsWith("Savings"));
        Assert.Contains(insights, i => i.Title.StartsWith("Spending is up 44%"));
        Assert.Contains(insights, i => i.Title.StartsWith("You spent more than you earned"));
        Assert.DoesNotContain(insights, i => i.Title.StartsWith("Checking")); // fresh statements aren't flagged
        Assert.Equal(insights.OrderBy(i => i.Severity), insights);
    }
}
