using SmartBudget.Application.Budgets;
using SmartBudget.Application.Dashboard;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Tests;

public class BudgetTests
{
    private static readonly Category Groceries = new(1, "FOOD_GROCERIES", "Groceries", 10, "Food", CategoryKind.Expense, 10, 30);
    private static readonly Category Dining = new(2, "FOOD_RESTAURANTS", "Restaurants", 10, "Food", CategoryKind.Expense, 20, 30);
    private static readonly Category Fuel = new(3, "AUTO_FUEL", "Gas & Fuel", 20, "Transportation", CategoryKind.Expense, 10, 20);
    private static readonly Category Shopping = new(4, "LIFE_SHOPPING", "Shopping", 30, "Lifestyle", CategoryKind.Expense, 10, 80);
    private static readonly Category Pay = new(5, "INC_PAYCHECK", "Paycheck", 40, "Income", CategoryKind.Income, 10, 5);
    private static readonly Category Savings = new(6, "SAVE_SAVINGS", "Savings", 50, "Savings", CategoryKind.Transfer, 10, 70);
    private static readonly Category[] All = [Groceries, Dining, Fuel, Shopping, Pay, Savings];

    private static long _id;
    private static LedgerTxn T(DateOnly d, decimal amount, Category c) =>
        new(++_id, 1, "Checking", d, c.Name, (long)(amount * 100), "Qfx") { Category = c };

    private static IReadOnlyList<LedgerTxn> Ledger()
    {
        var list = new List<LedgerTxn>();
        // Three prior months: groceries $400, dining $150, fuel $90, pay $3,000
        foreach (var m in new[] { 3, 4, 5 })
        {
            list.Add(T(new(2025, m, 5), -400m, Groceries));
            list.Add(T(new(2025, m, 9), -150m, Dining));
            list.Add(T(new(2025, m, 12), -90m, Fuel));
            list.Add(T(new(2025, m, 15), 3000m, Pay));
        }
        // June, data through June 15 (half the month)
        list.Add(T(new(2025, 6, 2), -250m, Groceries));
        list.Add(T(new(2025, 6, 4), -30m, Groceries));
        list.Add(T(new(2025, 6, 6), 20m, Groceries));     // refund reduces groceries
        list.Add(T(new(2025, 6, 7), -160m, Dining));
        list.Add(T(new(2025, 6, 8), -40m, Fuel));
        list.Add(T(new(2025, 6, 10), -75m, Shopping));
        list.Add(T(new(2025, 6, 11), -500m, Savings));    // transfer kind: never budgeted
        return list;
    }

    [Fact]
    public void Builds_status_pace_and_unbudgeted_for_a_month_in_progress()
    {
        var budgets = new Dictionary<long, long> { [Groceries.Id] = 50000, [Dining.Id] = 15000, [Fuel.Id] = 10000 };

        var month = BudgetCalculator.Build(Ledger(), All, budgets, new DateOnly(2025, 6, 1), asOf: new DateOnly(2025, 6, 15));

        Assert.True(month.IsInProgress);
        Assert.Equal(0.5, month.Elapsed);
        Assert.Equal(300000, month.AverageIncomeCents);

        var g = month.Budgeted.Single(b => b.Category == Groceries);
        Assert.Equal((26000L, 40000L, 52000L), (g.SpentCents, g.AverageCents, g.ProjectedCents!.Value));
        Assert.Equal(BudgetStatus.OnPaceToExceed, g.Status);   // $260 by mid-month → ~$520 vs $500

        Assert.Equal(BudgetStatus.OverBudget, month.Budgeted.Single(b => b.Category == Dining).Status);
        Assert.Equal(BudgetStatus.UnderBudget, month.Budgeted.Single(b => b.Category == Fuel).Status);

        var unbudgeted = Assert.Single(month.Unbudgeted);
        Assert.Equal((Shopping, 7500L), (unbudgeted.Category, unbudgeted.SpentCents));
        Assert.DoesNotContain(month.Budgeted.Concat(month.Unbudgeted), b => b.Category == Savings || b.Category == Pay);

        Assert.Equal(75000, month.TotalBudgetCents);
        Assert.Equal(46000, month.TotalSpentBudgetedCents); // 260 + 160 + 40
    }

    [Fact]
    public void Complete_month_has_no_pace_projection()
    {
        var budgets = new Dictionary<long, long> { [Groceries.Id] = 28000 };
        var month = BudgetCalculator.Build(Ledger(), All, budgets, new DateOnly(2025, 6, 1), asOf: new DateOnly(2025, 7, 3));

        Assert.False(month.IsInProgress);
        var g = Assert.Single(month.Budgeted);
        Assert.Null(g.ProjectedCents);
        Assert.Equal(BudgetStatus.NearLimit, g.Status); // $260 of $280 = 93%
    }

    [Theory]
    [InlineData(10001, 10000, null, BudgetStatus.OverBudget)]
    [InlineData(9000, 10000, null, BudgetStatus.NearLimit)]
    [InlineData(8999, 10000, null, BudgetStatus.UnderBudget)]
    [InlineData(10000, 10000, null, BudgetStatus.UnderBudget)]
    [InlineData(5000, 10000, 12000L, BudgetStatus.OnPaceToExceed)]
    [InlineData(5000, 10000, 9000L, BudgetStatus.UnderBudget)]
    public void Status_rules(long spent, long budget, long? projected, BudgetStatus expected)
    {
        Assert.Equal(expected, BudgetCalculator.StatusFor(spent, budget, projected));
    }

    [Fact]
    public void Suggestions_use_the_three_previous_months_rounded_up_to_ten_dollars()
    {
        var suggestions = BudgetCalculator.Suggest(Ledger(), All, new DateOnly(2025, 6, 1));

        Assert.Equal(new Dictionary<long, long> { [Groceries.Id] = 40000, [Dining.Id] = 15000, [Fuel.Id] = 9000 }, suggestions);
        Assert.Equal(41000, BudgetCalculator.RoundUpToTenDollars(40001));
        Assert.Equal(0, BudgetCalculator.RoundUpToTenDollars(0));
    }
}
