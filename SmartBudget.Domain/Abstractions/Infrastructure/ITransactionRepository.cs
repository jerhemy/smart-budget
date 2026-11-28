using SmartBudget.Domain.Models;
using SmartBudget.Domain.Transactions;

namespace SmartBudget.Domain.Abstractions.Infrastructure;

public interface ITransactionRepository
{
    /// <summary>Insert (id null) or update a manual transaction, including its category. Returns the transaction id.</summary>
    Task<long> SaveManualAsync(long? transactionId, long accountId, DateOnly date, string description, string? memo, decimal amount, long? categoryId, CancellationToken ct);

    Task<bool> UpsertTransactionAsync(long? transactionId, long accountId, DateOnly date, string title, string description, decimal amount, string type, CancellationToken ct);

    /// <summary>
    /// Date of the newest imported (non-manual) transaction, or of any transaction if nothing was imported.
    /// This is how far the statements go, i.e. where forecasting starts. Null when the account is empty.
    /// </summary>
    Task<DateOnly?> GetLastPostedDateAsync(long accountId, CancellationToken ct);

    Task<long> GetSumBeforeDateAsync(long accountId, DateOnly beforeDateExclusive, CancellationToken ct);

    Task<long> GetTotal(DateOnly beforeDateExclusive, CancellationToken ct);

    Task<IReadOnlyList<TransactionRow>> GetForRangeAsync(long accountId, DateOnly startInclusive, DateOnly endExclusive, CancellationToken ct);

    Task UpdateDateAsync(long transactionId, DateOnly newDate, CancellationToken ct);

    Task<InsertImportedResult> InsertImportedAsync(long accountId, string source, IReadOnlyList<ImportedTransaction> parsed, CancellationToken ct);

    Task<int> BulkInsertAsync(IReadOnlyList<Transaction> items, CancellationToken ct);

    Task<TransactionRow?> GetByIdAsync(long transactionId, CancellationToken ct);

    Task<bool> DeleteByIdAsync(long transactionId, CancellationToken ct);

    Task<bool> DeleteByAccountIdAsync(long accountId, CancellationToken ct);
}

