namespace SmartBudget.Domain.Transactions;

/// <param name="CategoryId">Category the user chose for this specific transaction (null = decided by rules).</param>
public sealed record TransactionRow(
    long Id,
    DateOnly Date,
    string Description,
    string Memo,
    long AmountCents,
    string Source,
    long? CategoryId = null);
