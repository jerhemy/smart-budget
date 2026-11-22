using SmartBudget.Application.Budgets;
using SmartBudget.Domain.Abstractions.Infrastructure;

namespace SmartBudget.Application.Services;

public sealed class BudgetService(CategoryService categories, IBudgetRepository budgets)
{
    public Task<IReadOnlyDictionary<long, long>> GetBudgetsAsync(CancellationToken ct) => budgets.GetAllAsync(ct);

    /// <summary>Budget vs actual for <paramref name="month"/>, using data up to the latest statement date.</summary>
    public async Task<BudgetMonth> GetMonthAsync(DateOnly month, CancellationToken ct)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var ledger = await categories.LoadLedgerAsync(month.AddMonths(-BudgetCalculator.AverageMonths), month.AddMonths(1), ct);
        var asOf = ledger.LatestDate ?? DateOnly.FromDateTime(DateTime.Today);
        return BudgetCalculator.Build(
            ledger.Transactions,
            await categories.GetCategoriesAsync(ct),
            await budgets.GetAllAsync(ct),
            month,
            asOf);
    }

    public Task SetAsync(IReadOnlyDictionary<long, long?> changes, CancellationToken ct) => budgets.SetAsync(changes, ct);

    /// <summary>Suggest budgets from the 3 full months before <paramref name="month"/>.</summary>
    public async Task<IReadOnlyDictionary<long, long>> SuggestAsync(DateOnly month, CancellationToken ct)
    {
        month = new DateOnly(month.Year, month.Month, 1);
        var ledger = await categories.LoadLedgerAsync(month.AddMonths(-BudgetCalculator.AverageMonths), month, ct);
        return BudgetCalculator.Suggest(ledger.Transactions, await categories.GetCategoriesAsync(ct), month);
    }
}
