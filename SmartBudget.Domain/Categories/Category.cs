namespace SmartBudget.Domain.Categories;

/// <summary>How a category counts in budgeting totals.</summary>
public enum CategoryKind
{
    /// <summary>Spending. Charges add to it; refunds in the same category reduce it.</summary>
    Expense,

    /// <summary>Income. Deposits add to it.</summary>
    Income,

    /// <summary>Money moved between your own accounts or into savings: neither income nor spending.</summary>
    Transfer,
}

public sealed record CategoryGroup(long Id, string Code, string Name, CategoryKind Kind, int SortOrder);

public sealed record Category(
    long Id,
    string? Code,
    string Name,
    long GroupId,
    string GroupName,
    CategoryKind Kind,
    int SortOrder,
    int GroupSortOrder)
{
    public const string InitialBalanceCode = "XFER_INITIAL";

    /// <summary>
    /// An account's starting money: neither income nor spending, never half of a transfer, never a merchant rule.
    /// </summary>
    public bool IsInitialBalance => Code == InitialBalanceCode;

    public string DisplayName => $"{GroupName} › {Name}";
}
