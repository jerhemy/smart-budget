using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Reports;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Tests;

public class ReportTests
{
    private static readonly Category Groceries = new(1, "FOOD_GROCERIES", "Groceries", 10, "Food", CategoryKind.Expense, 0, 0);
    private static readonly Category Dining = new(2, "FOOD_DINING", "Restaurants", 10, "Food", CategoryKind.Expense, 1, 0);
    private static readonly Category Rent = new(3, "HOME_RENT", "Rent", 20, "Housing", CategoryKind.Expense, 0, 1);
    private static readonly Category Pay = new(4, "INC_PAY", "Paycheck", 30, "Income", CategoryKind.Income, 0, 2);

    private static long _id;

    private static LedgerTxn T(DateOnly date, string desc, decimal amount, Category? category = null, long account = 1) =>
        new(++_id, account, $"Account {account}", date, desc, (long)(amount * 100), "Qfx") { Category = category };

    [Fact]
    public void Last_months_end_with_the_reference_month_and_compare_with_the_months_before()
    {
        var p = ReportPeriod.For(ReportRange.Last3Months, new DateOnly(2026, 2, 10));

        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2026, 2, 28)), (p.Start, p.End));
        Assert.Equal((new DateOnly(2025, 9, 1), new DateOnly(2025, 11, 30)), (p.PreviousStart, p.PreviousEnd));
        Assert.Equal(3, p.Months);
        Assert.Equal(12, ReportPeriod.For(ReportRange.Last12Months, new DateOnly(2026, 2, 10)).Months);
    }

    [Fact]
    public void Years_compare_with_the_same_months_a_year_earlier()
    {
        var ytd = ReportPeriod.For(ReportRange.YearToDate, new DateOnly(2024, 2, 10));
        Assert.Equal((new DateOnly(2024, 1, 1), new DateOnly(2024, 2, 29)), (ytd.Start, ytd.End));
        Assert.Equal((new DateOnly(2023, 1, 1), new DateOnly(2023, 2, 28)), (ytd.PreviousStart, ytd.PreviousEnd));

        var last = ReportPeriod.For(ReportRange.LastYear, new DateOnly(2024, 2, 10));
        Assert.Equal((new DateOnly(2023, 1, 1), new DateOnly(2023, 12, 31)), (last.Start, last.End));
        Assert.Equal((new DateOnly(2022, 1, 1), new DateOnly(2022, 12, 31)), (last.PreviousStart, last.PreviousEnd));
        Assert.Equal(12, last.Months);
    }

    [Fact]
    public void Calendar_years_follow_today_when_the_newest_statement_is_from_an_earlier_year()
    {
        var latest = new DateOnly(2026, 12, 28);
        var today = new DateOnly(2027, 1, 1);

        var ytd = ReportPeriod.For(ReportRange.YearToDate, latest, today);
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), (ytd.Start, ytd.End));

        var last = ReportPeriod.For(ReportRange.LastYear, latest, today);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (last.Start, last.End));

        // Rolling months still end with the newest statement month.
        var rolling = ReportPeriod.For(ReportRange.Last3Months, latest, today);
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)), (rolling.Start, rolling.End));

        // Within the same year, "This year" ends with the newest statement month, and future-dated statements are capped at today.
        var sameYear = ReportPeriod.For(ReportRange.YearToDate, new DateOnly(2027, 2, 10), new DateOnly(2027, 4, 5));
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 28)), (sameYear.Start, sameYear.End));
        Assert.Equal(new DateOnly(2027, 1, 31), ReportPeriod.For(ReportRange.Last3Months, new DateOnly(2027, 3, 1), today).End);
        Assert.Equal(new DateOnly(2027, 1, 31), ReportPeriod.For(ReportRange.Last3Months, null, today).End);
    }

    [Fact]
    public void Builds_totals_groups_and_monthly_category_trends()
    {
        var period = ReportPeriod.For(ReportRange.Last3Months, new DateOnly(2026, 3, 20));   // Jan–Mar, vs Oct–Dec
        var ledger = LedgerAnalytics.MarkTransfers(
        [
            // Comparison period
            T(new(2025, 10, 1), "ACME PAYROLL", 3000m, Pay),
            T(new(2025, 11, 5), "SAFEWAY", -200m, Groceries),
            // Period
            T(new(2026, 1, 1), "ACME PAYROLL", 3000m, Pay),
            T(new(2026, 2, 1), "ACME PAYROLL", 3000m, Pay),
            T(new(2026, 1, 3), "OAKWOOD RENT", -1200m, Rent),
            T(new(2026, 1, 9), "SAFEWAY", -100m, Groceries),
            T(new(2026, 3, 9), "SAFEWAY", -300m, Groceries),
            T(new(2026, 3, 10), "SAFEWAY REFUND", 50m, Groceries),          // nets against groceries
            T(new(2026, 2, 14), "BISTRO", -80m, Dining),
            T(new(2026, 2, 20), "MYSTERY SHOP", -40m),                      // uncategorised
            T(new(2026, 2, 21), "TO SAVINGS", -500m),                       // transfer pair: ignored
            T(new(2026, 2, 22), "FROM CHECKING", 500m, account: 2),
            // After the period
            T(new(2026, 4, 2), "SAFEWAY", -999m, Groceries),
        ]);

        var r = ReportBuilder.Build(ledger, period, new DateOnly(2026, 3, 20));

        Assert.Equal((600000L, 167000L), (r.Current.IncomeCents, r.Current.SpendingCents));
        Assert.Equal((300000L, 20000L), (r.Previous.IncomeCents, r.Previous.SpendingCents));
        Assert.True(r.CanCompare);
        Assert.True(r.IsLastMonthInProgress);
        Assert.Equal(2, r.TransfersExcluded);
        Assert.Equal(3, r.MonthsWithData);
        Assert.Equal(167000L / 3, r.AverageMonthlySpendingCents);
        Assert.Equal([130000L, 12000L, 25000L], r.Months.Select(m => m.SpendingCents));

        Assert.Equal(["Housing", "Food", "Uncategorized"], r.Groups.Select(g => g.Name));
        Assert.Equal([120000L, 43000L, 4000L], r.Groups.Select(g => g.TotalCents));
        Assert.Equal(20000L, r.Groups.Single(g => g.Name == "Food").PreviousCents);

        var groceries = r.Categories.Single(c => c.Name == "Groceries");
        Assert.Equal((35000L, 20000L), (groceries.TotalCents, groceries.PreviousCents));
        Assert.Equal([10000L, 0L, 25000L], groceries.MonthlyCents);
        Assert.Null(r.Categories.Single(c => c.Name == "Uncategorized").CategoryId);

        var income = Assert.Single(r.IncomeSources);
        Assert.Equal(("ACME PAYROLL", "Paycheck", 600000L, 300000L, 2), (income.Name, income.CategoryName, income.TotalCents, income.PreviousCents, income.Count));

        Assert.Equal("OAKWOOD RENT", r.LargestExpenses[0].Description);
        Assert.DoesNotContain(r.LargestExpenses, t => t.IsTransfer);
        Assert.Equal(10, r.Transactions.Count);
        Assert.True(r.Transactions[0].Date >= r.Transactions[^1].Date);
    }

    [Fact]
    public void Does_not_compare_with_a_period_the_statements_only_partly_cover()
    {
        var period = ReportPeriod.For(ReportRange.Last3Months, new DateOnly(2026, 3, 20));   // vs Oct–Dec

        // Statements start in December: October and November would look like "no spending".
        var partial = ReportBuilder.Build(
        [
            T(new(2025, 12, 5), "SAFEWAY", -200m, Groceries),
            T(new(2026, 1, 9), "SAFEWAY", -100m, Groceries),
        ], period, new DateOnly(2026, 3, 20));
        Assert.False(partial.CanCompare);

        var none = ReportBuilder.Build([T(new(2026, 1, 9), "SAFEWAY", -100m, Groceries)], period, new DateOnly(2026, 3, 31));
        Assert.False(none.CanCompare);
        Assert.False(none.IsLastMonthInProgress);

        var empty = ReportBuilder.Build([], period, null);
        Assert.False(empty.HasData);
        Assert.Equal(0, empty.AverageMonthlySpendingCents);
    }

    [Fact]
    public void Csv_quotes_text_and_neutralises_formulas()
    {
        var csv = ReportCsv.Write(
        [
            T(new(2026, 1, 9), "SAFEWAY, \"STORE\" 12", -100.5m, Groceries),
            T(new(2026, 1, 10), "=HYPERLINK(1)", 20m),
        ]);

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Date,Account,Description,Amount,Type,Category group,Category", lines[0]);
        Assert.Equal("2026-01-09,Account 1,\"SAFEWAY, \"\"STORE\"\" 12\",-100.50,Spending,Food,Groceries", lines[1]);
        Assert.Equal("2026-01-10,Account 1,'=HYPERLINK(1),20.00,Income,,", lines[2]);
    }
}
