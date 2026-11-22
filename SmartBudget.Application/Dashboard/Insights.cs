namespace SmartBudget.Application.Dashboard;

public enum InsightSeverity
{
    Critical,
    Warning,
    Info,
    Good,
}

public enum InsightAction
{
    None,
    Import,
    Recurring,
    Account,
    Categories,
    Budgets,
}

/// <summary>One "needs attention" item for the dashboard.</summary>
public sealed record Insight(
    InsightSeverity Severity,
    string Title,
    string Detail,
    InsightAction Action = InsightAction.None,
    long? AccountId = null,
    DateOnly? Date = null);
