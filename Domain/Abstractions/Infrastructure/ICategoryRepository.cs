using SmartBudget.Domain.Categories;

namespace SmartBudget.Domain.Abstractions.Infrastructure;

public interface ICategoryRepository
{
    Task<IReadOnlyList<CategoryGroup>> GetGroupsAsync(CancellationToken ct);

    /// <summary>Active categories ordered by group then name.</summary>
    Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken ct);

    Task<Category> AddAsync(long groupId, string name, CancellationToken ct);

    /// <summary>Merchant rules: merchant key → category id.</summary>
    Task<IReadOnlyDictionary<string, long>> GetRulesAsync(CancellationToken ct);

    /// <summary>Create or replace the rule for a merchant; a null category removes it.</summary>
    Task SetRuleAsync(string merchantKey, long? categoryId, CancellationToken ct);

    /// <summary>Set (or clear, with null) the category chosen for one transaction.</summary>
    Task SetTransactionCategoryAsync(long transactionId, long? categoryId, CancellationToken ct);
}
