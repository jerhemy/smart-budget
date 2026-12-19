using SmartBudget.Domain.Accounts;

namespace SmartBudget.Infrastructure;

public sealed record AccountListItem(long Id, string Name, long OpeningBalanceCents);

public interface IAccountRepository
{
    Task<int> BulkInsertAsync(IReadOnlyList<Account> accounts, CancellationToken ct);

    Task<IReadOnlyList<Account>> GetAllAsync(CancellationToken ct);

    Task<Account?> GetByIdAsync(long accountId, CancellationToken ct);

    Task<Account?> GetByExternalKeyAsync(string externalKey, CancellationToken ct);

    Task<bool> UpsertAsync(long accountId, string accountName, CancellationToken ct);

    Task<Account> CreateForImportAsync(string accountName, string externalKey, CancellationToken ct);

    /// <summary>
    /// Adds an account the user keeps by hand, with no bank identity, so statements never match it.
    /// </summary>
    /// <param name="openingBalanceCents">Balance before any transactions; negative for money owed on a card.</param>
    Task<Account> CreateManualAsync(string accountName, AccountKind kind, long openingBalanceCents, long? creditLimitCents, CancellationToken ct);

    /// <summary>Changes the account's display name. Imports still match it by its external key.</summary>
    /// <returns>False if there was no such account.</returns>
    Task<bool> RenameAsync(long accountId, string name, CancellationToken ct);

    /// <summary>Sets the user's choice of account kind; null goes back to what the statements say.</summary>
    /// <returns>False if there was no such account.</returns>
    Task<bool> SetKindAsync(long accountId, AccountKind? kind, CancellationToken ct);

    /// <summary>Sets the credit limit of a credit card account; null removes it.</summary>
    /// <returns>False if there was no such account.</returns>
    Task<bool> SetCreditLimitAsync(long accountId, long? limitCents, CancellationToken ct);

    /// <summary>Sets the address of the bank's website for the account; null removes it.</summary>
    /// <returns>False if there was no such account.</returns>
    Task<bool> SetWebsiteAsync(long accountId, string? url, CancellationToken ct);

    Task<int> CountTransactionsAsync(long accountId, CancellationToken ct);

    /// <summary>Permanently deletes the account and every record that belongs to it.</summary>
    /// <returns>False if there was no such account.</returns>
    Task<bool> DeleteAsync(long accountId, CancellationToken ct);
}

