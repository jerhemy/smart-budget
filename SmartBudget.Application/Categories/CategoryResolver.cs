using SmartBudget.Application.Dashboard;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Application.Categories;

/// <summary>Where a transaction's category came from (highest priority first).</summary>
public enum CategorySource
{
    /// <summary>The user picked a category for this one transaction.</summary>
    Manual,

    /// <summary>The user's "always categorize this merchant as …" rule.</summary>
    MerchantRule,

    /// <summary>Built-in keyword rules.</summary>
    Automatic,

    /// <summary>
    /// A large recurring deposit assumed to be pay. Only a guess: a monthly transfer from another of the
    /// user's accounts looks the same, so transfer matching may still pair it.
    /// </summary>
    RecurringDeposit,

    None,
}

public sealed record ResolvedCategory(Category? Category, CategorySource Source)
{
    public static readonly ResolvedCategory None = new(null, CategorySource.None);
    public CategoryKind? Kind => Category?.Kind;
}

/// <summary>
/// Decides each transaction's category at read time, so a new merchant rule immediately re-categorises past
/// transactions. Priority: per-transaction choice → merchant rule → built-in rules → detected paycheck.
/// </summary>
public sealed class CategoryResolver
{
    public const string PaycheckCode = "INC_PAYCHECK";
    private const long MinPaycheckCents = 30000; // a recurring deposit of $300+ is treated as pay

    private readonly Dictionary<long, Category> _byId;
    private readonly Dictionary<string, Category> _byCode;
    private readonly IReadOnlyDictionary<string, long> _merchantRules;
    private readonly IReadOnlySet<long> _recurringIncomeIds;

    public CategoryResolver(
        IReadOnlyList<Category> categories,
        IReadOnlyDictionary<string, long> merchantRules,
        IReadOnlySet<long>? recurringIncomeTransactionIds = null)
    {
        Categories = categories;
        _byId = categories.ToDictionary(c => c.Id);
        _byCode = categories.Where(c => c.Code is not null).ToDictionary(c => c.Code!, StringComparer.Ordinal);
        _merchantRules = merchantRules;
        _recurringIncomeIds = recurringIncomeTransactionIds ?? new HashSet<long>();
    }

    public IReadOnlyList<Category> Categories { get; }

    public Category? Find(long id) => _byId.GetValueOrDefault(id);

    public ResolvedCategory Resolve(long transactionId, string description, long amountCents, long? explicitCategoryId)
    {
        if (explicitCategoryId is { } id && _byId.TryGetValue(id, out var chosen))
            return new ResolvedCategory(chosen, CategorySource.Manual);

        if (_merchantRules.TryGetValue(LedgerAnalytics.MerchantKey(description), out var ruleId) && _byId.TryGetValue(ruleId, out var ruled))
            return new ResolvedCategory(ruled, CategorySource.MerchantRule);

        if (BuiltInCategoryRules.Match(description, amountCents) is { } code && _byCode.TryGetValue(code, out var builtIn))
            return new ResolvedCategory(builtIn, CategorySource.Automatic);

        if (amountCents >= MinPaycheckCents && _recurringIncomeIds.Contains(transactionId) && _byCode.TryGetValue(PaycheckCode, out var pay))
            return new ResolvedCategory(pay, CategorySource.RecurringDeposit);

        return ResolvedCategory.None;
    }
}
