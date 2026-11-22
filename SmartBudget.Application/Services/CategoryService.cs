using SmartBudget.Application.Categories;
using SmartBudget.Application.Dashboard;
using SmartBudget.Application.Recurring;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Categories;
using SmartBudget.Infrastructure;

namespace SmartBudget.Application.Services;

/// <summary>An uncategorised merchant worth reviewing: categorising it once creates a rule for every past and future transaction.</summary>
public sealed record UncategorizedMerchant(string MerchantKey, string ExampleDescription, int Count, long SpendingCents, long IncomeCents, DateOnly LastDate);

public sealed record MerchantRule(string MerchantKey, Category Category);

/// <summary>Transactions across all accounts for a date range, with transfers matched and categories resolved.</summary>
public sealed record CategorizedLedger(IReadOnlyList<LedgerTxn> Transactions, DateOnly? LatestDate);

public sealed class CategoryService(
    ICategoryRepository categories,
    IAccountRepository accounts,
    ITransactionRepository transactions,
    RecurringService recurring)
{
    public Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken ct) => categories.GetAllAsync(ct);

    public Task<IReadOnlyList<CategoryGroup>> GetGroupsAsync(CancellationToken ct) => categories.GetGroupsAsync(ct);

    public Task<Category> AddCategoryAsync(long groupId, string name, CancellationToken ct) => categories.AddAsync(groupId, name, ct);

    /// <param name="recurringSnapshots">When given, recurring deposits of $300+ are treated as paychecks.</param>
    public async Task<CategoryResolver> GetResolverAsync(IEnumerable<RecurringSnapshot>? recurringSnapshots, CancellationToken ct)
    {
        var all = await categories.GetAllAsync(ct);
        var rules = await categories.GetRulesAsync(ct);
        return new CategoryResolver(all, rules, recurringSnapshots is null ? null : RecurringIncomeIds(recurringSnapshots));
    }

    public static IReadOnlySet<long> RecurringIncomeIds(IEnumerable<RecurringSnapshot> snapshots) =>
        snapshots.SelectMany(s => s.Series)
            .Where(s => s.Series.Kind == RecurringKind.Income)
            .SelectMany(s => s.Series.TransactionIds)
            .ToHashSet();

    /// <summary>Attach each transaction's resolved category.</summary>
    public static IReadOnlyList<LedgerTxn> ApplyCategories(IEnumerable<LedgerTxn> ledger, CategoryResolver resolver) =>
        ledger.Select(t =>
        {
            var r = resolver.Resolve(t.Id, t.Description, t.AmountCents, t.ExplicitCategoryId);
            return t with { Category = r.Category, CategorySource = r.Source };
        }).ToArray();

    /// <summary>
    /// Categorise one transaction. With <paramref name="applyToMerchant"/>, saves a merchant rule instead so every
    /// transaction from the same merchant (past and future) follows it.
    /// </summary>
    public async Task CategorizeAsync(long transactionId, string description, long? categoryId, bool applyToMerchant, CancellationToken ct)
    {
        if (applyToMerchant)
        {
            await categories.SetRuleAsync(LedgerAnalytics.MerchantKey(description), categoryId, ct);
            await categories.SetTransactionCategoryAsync(transactionId, null, ct); // let the rule apply
        }
        else
        {
            await categories.SetTransactionCategoryAsync(transactionId, categoryId, ct);
        }
    }

    public Task SetMerchantRuleAsync(string merchantKey, long? categoryId, CancellationToken ct) =>
        categories.SetRuleAsync(merchantKey, categoryId, ct);

    public async Task<IReadOnlyList<MerchantRule>> GetRulesAsync(CancellationToken ct)
    {
        var all = (await categories.GetAllAsync(ct)).ToDictionary(c => c.Id);
        var rules = await categories.GetRulesAsync(ct);
        return rules.Where(r => all.ContainsKey(r.Value))
            .Select(r => new MerchantRule(r.Key, all[r.Value]))
            .OrderBy(r => r.Category.GroupSortOrder).ThenBy(r => r.Category.Name).ThenBy(r => r.MerchantKey)
            .ToArray();
    }

    /// <summary>Newest statement date across all accounts (null when there are no transactions).</summary>
    public async Task<DateOnly?> GetLatestStatementDateAsync(CancellationToken ct)
    {
        DateOnly? latest = null;
        foreach (var a in await accounts.GetAllAsync(ct))
            if (await transactions.GetLastPostedDateAsync(a.Id, ct) is { } d && (latest is null || d > latest)) latest = d;
        return latest;
    }

    /// <summary>All accounts' transactions in [start, endExclusive), transfers matched, categories resolved.</summary>
    public async Task<CategorizedLedger> LoadLedgerAsync(DateOnly start, DateOnly endExclusive, CancellationToken ct)
    {
        var ledger = new List<LedgerTxn>();
        var snapshots = new List<RecurringSnapshot>();
        DateOnly? latest = null;

        foreach (var a in await accounts.GetAllAsync(ct))
        {
            var rows = await transactions.GetForRangeAsync(a.Id, start, endExclusive, ct);
            ledger.AddRange(rows.Select(r => new LedgerTxn(r.Id, a.Id, a.Name, r.Date, r.Description ?? "", r.AmountCents, r.Source)
            {
                ExplicitCategoryId = r.CategoryId,
            }));
            snapshots.Add(await recurring.GetSnapshotAsync(a.Id, ct));

            if (await transactions.GetLastPostedDateAsync(a.Id, ct) is { } d && (latest is null || d > latest)) latest = d;
        }

        var resolver = await GetResolverAsync(snapshots, ct);
        return new CategorizedLedger(LedgerAnalytics.MarkTransfers(ApplyCategories(ledger, resolver)), latest);
    }

    /// <summary>Merchants with uncategorised transactions in the ledger, biggest first.</summary>
    public static IReadOnlyList<UncategorizedMerchant> FindUncategorized(IReadOnlyList<LedgerTxn> ledger) =>
        ledger.Where(t => t.Category is null && !t.IsTransfer)
            .GroupBy(t => LedgerAnalytics.MerchantKey(t.Description))
            .Select(g => new UncategorizedMerchant(
                g.Key,
                g.GroupBy(t => t.Description.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).First().Key,
                g.Count(),
                g.Sum(t => Math.Max(-t.AmountCents, 0)),
                g.Sum(t => Math.Max(t.AmountCents, 0)),
                g.Max(t => t.Date)))
            .OrderByDescending(m => m.SpendingCents + m.IncomeCents)
            .ToArray();
}
