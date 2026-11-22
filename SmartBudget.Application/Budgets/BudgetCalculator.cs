using SmartBudget.Application.Dashboard;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Application.Budgets;

public enum BudgetStatus
{
    /// <summary>No budget set for this category.</summary>
    None,
    UnderBudget,

    /// <summary>Month in progress and spending is ahead of an even pace (would end over budget).</summary>
    OnPaceToExceed,

    /// <summary>90% or more used, but not yet the whole budget.</summary>
    NearLimit,
    OverBudget,
}

/// <param name="BudgetCents">Monthly budget, or null when the category has none.</param>
/// <param name="SpentCents">Net spending this month (refunds in the category reduce it).</param>
/// <param name="AverageCents">Average monthly spending over the previous <see cref="BudgetCalculator.AverageMonths"/> full months.</param>
/// <param name="ProjectedCents">Month in progress: spending extrapolated to month end at the current pace.</param>
public sealed record BudgetLine(
    Category Category,
    long? BudgetCents,
    long SpentCents,
    long AverageCents,
    long? ProjectedCents,
    BudgetStatus Status)
{
    public long RemainingCents => (BudgetCents ?? 0) - SpentCents;
    public double UsedFraction => BudgetCents is > 0 ? (double)SpentCents / BudgetCents.Value : 0;
}

/// <param name="Elapsed">Share of the month covered by data (1.0 for a complete month).</param>
public sealed record BudgetMonth(
    DateOnly Month,
    DateOnly AsOf,
    double Elapsed,
    IReadOnlyList<BudgetLine> Budgeted,
    IReadOnlyList<BudgetLine> Unbudgeted,
    long AverageIncomeCents)
{
    public bool IsInProgress => Elapsed < 1.0;
    public long TotalBudgetCents => Budgeted.Sum(b => b.BudgetCents ?? 0);
    public long TotalSpentBudgetedCents => Budgeted.Sum(b => b.SpentCents);
    public long UnbudgetedSpentCents => Unbudgeted.Sum(b => b.SpentCents);
    public long TotalSpentCents => TotalSpentBudgetedCents + UnbudgetedSpentCents;
}

/// <summary>Pure budget maths over a categorised ledger, so it can be unit-tested.</summary>
public static class BudgetCalculator
{
    public const int AverageMonths = 3;

    public static BudgetMonth Build(
        IReadOnlyList<LedgerTxn> ledger,
        IReadOnlyList<Category> categories,
        IReadOnlyDictionary<long, long> budgets,
        DateOnly month,
        DateOnly asOf)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var monthEnd = month.AddMonths(1).AddDays(-1);
        var through = asOf < monthEnd ? asOf : monthEnd;
        var elapsed = through < month ? 0 : (double)through.Day / monthEnd.Day;

        var spent = SpendByCategory(ledger, month, monthEnd);
        var averageStart = month.AddMonths(-AverageMonths);
        var averages = SpendByCategory(ledger, averageStart, month.AddDays(-1))
            .ToDictionary(kv => kv.Key, kv => kv.Value / AverageMonths);

        var averageIncome = ledger.Where(t => t.Date >= averageStart && t.Date < month).Sum(t => t.IncomeCents) / AverageMonths;

        var budgeted = new List<BudgetLine>();
        var unbudgeted = new List<BudgetLine>();
        foreach (var c in categories.Where(c => c.Kind == CategoryKind.Expense))
        {
            var s = spent.GetValueOrDefault(c.Id);
            var avg = averages.GetValueOrDefault(c.Id);

            if (budgets.TryGetValue(c.Id, out var budget))
            {
                long? projected = elapsed is > 0 and < 1 ? (long)Math.Round(s / elapsed) : null;
                budgeted.Add(new BudgetLine(c, budget, s, avg, projected, StatusFor(s, budget, projected)));
            }
            else if (s > 0 || avg > 0)
            {
                unbudgeted.Add(new BudgetLine(c, null, s, avg, null, BudgetStatus.None));
            }
        }

        return new BudgetMonth(
            month, through, elapsed,
            budgeted.OrderBy(b => b.Category.GroupSortOrder).ThenBy(b => b.Category.SortOrder).ToArray(),
            unbudgeted.OrderByDescending(b => Math.Max(b.SpentCents, b.AverageCents)).ToArray(),
            averageIncome);
    }

    public static BudgetStatus StatusFor(long spentCents, long budgetCents, long? projectedCents)
    {
        if (spentCents > budgetCents) return BudgetStatus.OverBudget;
        // A fixed bill that exactly matches its budget is fine, not a warning.
        if (budgetCents > 0 && spentCents >= budgetCents * 0.9 && spentCents < budgetCents) return BudgetStatus.NearLimit;
        if (projectedCents is { } p && p > budgetCents) return BudgetStatus.OnPaceToExceed;
        return BudgetStatus.UnderBudget;
    }

    /// <summary>
    /// Suggested monthly budgets: the average of the last <see cref="AverageMonths"/> full months before
    /// <paramref name="month"/>, rounded up to the next $10. Categories with no spending get no suggestion.
    /// </summary>
    public static IReadOnlyDictionary<long, long> Suggest(IReadOnlyList<LedgerTxn> ledger, IReadOnlyList<Category> categories, DateOnly month)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var expense = categories.Where(c => c.Kind == CategoryKind.Expense).Select(c => c.Id).ToHashSet();
        return SpendByCategory(ledger, month.AddMonths(-AverageMonths), month.AddDays(-1))
            .Where(kv => expense.Contains(kv.Key) && kv.Value > 0)
            .ToDictionary(kv => kv.Key, kv => RoundUpToTenDollars(kv.Value / AverageMonths));
    }

    public static long RoundUpToTenDollars(long cents) => cents <= 0 ? 0 : (long)Math.Ceiling(cents / 1000.0) * 1000;

    private static Dictionary<long, long> SpendByCategory(IReadOnlyList<LedgerTxn> ledger, DateOnly start, DateOnly endInclusive) =>
        ledger.Where(t => t.Date >= start && t.Date <= endInclusive && t.Category is { Kind: CategoryKind.Expense } && t.SpendingCents != 0)
            .GroupBy(t => t.Category!.Id)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.SpendingCents));
}
