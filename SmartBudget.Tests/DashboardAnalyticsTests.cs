using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Recurring;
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

    [Fact]
    public void Money_owed_on_a_card_does_not_raise_the_overdraft_warning()
    {
        var today = new DateOnly(2025, 6, 20);
        var accounts = new[]
        {
            new AccountOverview(1, "Checking", 50_000, 0, today, [50_000]),
            new AccountOverview(2, "Line of credit", -300_000, 0, today, [-300_000]) { IsCreditCard = true },
        };
        var combined = new ForecastSummary(Enumerable.Repeat(-250_000L, 91).ToArray(), 0, today); // cash minus debt
        var cash = new ForecastSummary(Enumerable.Repeat(50_000L, 91).ToArray(), 0, today);
        var period = new PeriodSummary(new(2025, 6, 1), today, 200_000, 100_000);

        IReadOnlyList<Insight> Build(ForecastSummary? cashForecast) => DashboardService.BuildInsights(
            today, today, accounts, combined, period, period, 100_000, [], [], cashForecast: cashForecast);

        Assert.DoesNotContain(Build(cash), i => i.Title.Contains("negative"));

        // The bank accounts running dry still does.
        var dry = new ForecastSummary(Enumerable.Range(0, 91).Select(i => 50_000L - i * 2_000L).ToArray(), 0, today);
        Assert.Contains(Build(dry), i => i.Title.Contains("negative in 26 days") && i.Detail.Contains("bank accounts"));
    }

    // ---- Expected deposits for the rest of the month ----

    private static readonly DateOnly Horizon = new(2025, 6, 18);

    /// <summary>A monthly deposit last seen May 27, due on the 27th; statements run through June 18.</summary>
    private static RecurringSeriesStatus Monthly(string name, long cents, RecurringKind kind = RecurringKind.Income,
        long[]? ids = null, bool included = true) =>
        new(new RecurringSeries($"k:{name}", name, kind, RecurringCadence.Monthly, cents, 0.9, 6,
                new DateOnly(2024, 12, 27), new DateOnly(2025, 5, 27), [27], ids ?? [], ""),
            IsActive: true, IsIncluded: included);

    private static (string, RecurringSnapshot)[] Recurring(params RecurringSeriesStatus[] series) =>
        [("Checking", new RecurringSnapshot(1, Horizon, series))];

    [Fact]
    public void Expected_income_is_the_recurring_deposits_still_due_this_month()
    {
        var june = new DateOnly(2025, 6, 1);
        var biweekly = new RecurringSeriesStatus(
            new RecurringSeries("k:pay", "ACME PAYROLL", RecurringKind.Income, RecurringCadence.Biweekly, 150_000, 0.9, 12,
                new DateOnly(2025, 1, 3), new DateOnly(2025, 6, 13), [], [], ""),
            IsActive: true, IsIncluded: true);

        var expected = DashboardService.BuildExpectedIncome([], Recurring(
            biweekly,                                              // Jun 27 (Jun 13 is already in the statements)
            Monthly("PENSION", 80_000),                            // Jun 27
            Monthly("RENT", -120_000, RecurringKind.Bill),         // a bill, not income
            Monthly("OLD JOB", 90_000, included: false)), june);   // excluded from the forecast by the user

        Assert.Equal(new DateOnly(2025, 6, 30), expected.Through);
        Assert.Equal([("ACME PAYROLL", new DateOnly(2025, 6, 27)), ("PENSION", new DateOnly(2025, 6, 27))],
            expected.Deposits.Select(d => (d.Name, d.Date)));
        Assert.Equal(230_000, expected.TotalCents);

        // Nothing is expected for a month the statements already cover.
        Assert.Empty(DashboardService.BuildExpectedIncome([], Recurring(biweekly), new DateOnly(2025, 5, 1)).Deposits);
    }

    [Fact]
    public void A_recurring_deposit_that_is_really_a_transfer_is_not_expected_income()
    {
        // The same $500 leaves Savings and lands in Checking every month: matched as transfers, so not income.
        var txns = new List<LedgerTxn>();
        var ids = new List<long>();
        foreach (var m in new[] { 3, 4, 5 })
        {
            txns.Add(T(2, new DateOnly(2025, m, 27), "TRANSFER TO CHECKING", -500m));
            var deposit = T(1, new DateOnly(2025, m, 27), "TRANSFER FROM SAVINGS", 500m);
            txns.Add(deposit);
            ids.Add(deposit.Id);
        }
        var marked = LedgerAnalytics.MarkTransfers(txns);

        var expected = DashboardService.BuildExpectedIncome(
            marked, Recurring(Monthly("TRANSFER FROM SAVINGS", 50_000, ids: [.. ids])), new DateOnly(2025, 6, 1));

        Assert.Empty(expected.Deposits);
    }

    [Theory]
    // Behind so far, but payday covers it: informational, not a warning.
    [InlineData(100_000, 180_000, 150_000, InsightSeverity.Info, "Spending is ahead of income so far",
        "Net -$800 so far; +$1,500 expected by Jun 30 brings the month to $700.")]
    // Behind even after the expected deposits.
    [InlineData(100_000, 300_000, 150_000, InsightSeverity.Warning, "You're on track to spend more than you earn",
        "Net -$2,000 so far; +$1,500 expected by Jun 30 still leaves the month at -$500.")]
    // Already ahead: the good news, plus what is still coming.
    [InlineData(200_000, 150_000, 150_000, InsightSeverity.Good, "You kept 25% of your income",
        "Net $500 so far; +$1,500 expected by Jun 30 brings the month to $2,000.")]
    // Nothing expected: unchanged behaviour.
    [InlineData(100_000, 180_000, 0, InsightSeverity.Warning, "You spent more than you earned",
        "Spending $1,800.00 vs income $1,000.00 (-$800.00).")]
    public void Earned_vs_spent_insight_counts_expected_deposits(
        long income, long spending, long expectedCents, InsightSeverity severity, string title, string detail)
    {
        var expected = new ExpectedIncome(new DateOnly(2025, 6, 30), expectedCents == 0
            ? []
            : [new UpcomingItem(new DateOnly(2025, 6, 27), "ACME PAYROLL", 1, "Checking", expectedCents, RecurringCadence.Biweekly)]);

        var insights = DashboardService.BuildInsights(
            today: new DateOnly(2025, 6, 20),
            referenceDate: Horizon,
            accounts: [],
            new ForecastSummary(new long[91], 0, null),
            thisPeriod: new PeriodSummary(new(2025, 6, 1), Horizon, income, spending),
            prevPeriod: new PeriodSummary(new(2025, 5, 1), new(2025, 5, 18), 0, 0),
            averageSpendingCents: 0,
            ledger: [],
            recurringByAccount: [],
            expectedIncome: expected);

        var insight = Assert.Single(insights);
        Assert.Equal(severity, insight.Severity);
        Assert.StartsWith(title, insight.Title);
        Assert.Equal(detail, insight.Detail);
    }
}
