namespace SmartBudget.Domain.Transactions;
public sealed class Transaction
{
    public long Id { get; init; }
    public long AccountId { get; init; }

    /// <summary>
    /// Local calendar date (stored as 'YYYY-MM-DD' in SQLite).
    /// </summary>
    public DateOnly TxnDate { get; init; }
    public DateOnly PostedDate { get; init; }
    public required string Title { get; init; }

    public string? Description { get; init; }

    public string? Memo { get; init; }

    public int? Category { get; init; }

    /// <summary>
    /// Signed amount in cents. Deposits are +, charges are -.
    /// </summary>
    public long AmountCents { get; init; }

    public decimal Amount => AmountCents / 100m;

    public bool IsCleared { get; init; }
    public DateTime CreatedUtc { get; init; }

    /// <summary>
    /// Origin of transaction, e.g. "manual", "OFX", "CSV".
    /// Always non-null; default is "manual".
    /// </summary>
    public required string Source { get; init; }

    /// <summary>
    /// External transaction id for imports, e.g. OFX/QFX FITID.
    /// Used as the primary de-dupe key when present.
    /// </summary>
    public string? ExternalId { get; init; }

    /// <summary>
    /// Stable fallback hash when ExternalId is missing.
    /// Unique per (AccountId, Source) in DB.
    /// </summary>
    public string? ImportHash { get; init; }

    /// <summary>
    /// Optional check number from OFX <CHECKNUM> or user entry.
    /// </summary>
    public string? CheckNumber { get; init; }

    public TransactionType Type { get; init; }
}