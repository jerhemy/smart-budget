using Dapper;
using SmartBudget.Domain.Accounts;

namespace SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

public class AccountRepository(SqliteConnectionFactory factory) : IAccountRepository
{
    public Task<int> BulkInsertAsync(IReadOnlyList<Account> accounts, CancellationToken ct)
    {
        throw new NotImplementedException();
    }

    public async Task<IReadOnlyList<Account>> GetAllAsync(CancellationToken ct)
    {
        const string sql = """
           SELECT id AS Id,
                  name AS Name,
                  opening_balance_cents AS OpeningBalanceCents,
                  currency_code AS CurrencyCode,
                  is_active AS IsActive,
                  created_utc AS CreatedUtc,
                  external_key AS ExternalKey,
                  kind AS Kind,
                  credit_limit_cents AS CreditLimitCents,
                  website_url AS WebsiteUrl
           FROM accounts
           ORDER BY name;
        """;


        using var conn = factory.CreateOpenConnection();
        var rows = await conn.QueryAsync<Account>(new CommandDefinition(sql, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<Account?> GetByIdAsync(long accountId, CancellationToken ct)
    {
        const string sql = """
           SELECT id AS Id,
                  name AS Name,
                  opening_balance_cents AS OpeningBalanceCents,
                  currency_code AS CurrencyCode,
                  is_active AS IsActive,
                  created_utc AS CreatedUtc,
                  external_key AS ExternalKey,
                  kind AS Kind,
                  credit_limit_cents AS CreditLimitCents,
                  website_url AS WebsiteUrl
           FROM accounts
           WHERE id = @accountId
           LIMIT 1;
        """;

        using var conn = factory.CreateOpenConnection();
        return await conn.QuerySingleOrDefaultAsync<Account>(new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
    }

    public async Task<Account?> GetByExternalKeyAsync(string externalKey, CancellationToken ct)
    {
        const string sql = """
           SELECT id AS Id,
                  name AS Name,
                  opening_balance_cents AS OpeningBalanceCents,
                  currency_code AS CurrencyCode,
                  is_active AS IsActive,
                  created_utc AS CreatedUtc,
                  external_key AS ExternalKey,
                  kind AS Kind,
                  credit_limit_cents AS CreditLimitCents,
                  website_url AS WebsiteUrl
           FROM accounts
           WHERE external_key = @externalKey
           LIMIT 1;
        """;

        using var conn = factory.CreateOpenConnection();
        return await conn.QuerySingleOrDefaultAsync<Account>(new CommandDefinition(sql, new { externalKey }, cancellationToken: ct));
    }

    public async Task<bool> UpsertAsync(long accountId, string accountName, CancellationToken ct)
    {
        const string sql = """
                               INSERT INTO accounts 
                               (id, name) 
                               VALUES 
                               (@accountId, @accountName);
                           """;

        using var conn = factory.CreateOpenConnection();
        var rows = await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    accountId,
                    accountName,
                },
                cancellationToken: ct));

        return rows == 1;
    }

    public async Task<Account> CreateForImportAsync(string accountName, string externalKey, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO accounts (name, external_key)
            VALUES (@accountName, @externalKey)
            RETURNING id, name AS Name, opening_balance_cents AS OpeningBalanceCents,
                      currency_code AS CurrencyCode, is_active AS IsActive,
                      created_utc AS CreatedUtc, external_key AS ExternalKey, kind AS Kind,
                      credit_limit_cents AS CreditLimitCents, website_url AS WebsiteUrl;
        """;

        using var conn = factory.CreateOpenConnection();
        return await conn.QuerySingleAsync<Account>(
            new CommandDefinition(sql, new { accountName, externalKey }, cancellationToken: ct));
    }

    public async Task<Account> CreateManualAsync(
        string accountName, AccountKind kind, long openingBalanceCents, long? creditLimitCents, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO accounts (name, opening_balance_cents, kind, credit_limit_cents)
            VALUES (@accountName, @openingBalanceCents, @kind, @creditLimitCents)
            RETURNING id, name AS Name, opening_balance_cents AS OpeningBalanceCents,
                      currency_code AS CurrencyCode, is_active AS IsActive,
                      created_utc AS CreatedUtc, external_key AS ExternalKey, kind AS Kind,
                      credit_limit_cents AS CreditLimitCents, website_url AS WebsiteUrl;
        """;

        using var conn = factory.CreateOpenConnection();
        return await conn.QuerySingleAsync<Account>(new CommandDefinition(
            sql, new { accountName, openingBalanceCents, kind = kind.ToString(), creditLimitCents }, cancellationToken: ct));
    }

    public async Task<bool> RenameAsync(long accountId, string name, CancellationToken ct)
    {
        const string sql = "UPDATE accounts SET name = @name WHERE id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, name }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> SetKindAsync(long accountId, AccountKind? kind, CancellationToken ct)
    {
        const string sql = "UPDATE accounts SET kind = @kind WHERE id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, kind = kind?.ToString() }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> SetCreditLimitAsync(long accountId, long? limitCents, CancellationToken ct)
    {
        const string sql = "UPDATE accounts SET credit_limit_cents = @limitCents WHERE id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, limitCents }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> SetWebsiteAsync(long accountId, string? url, CancellationToken ct)
    {
        const string sql = "UPDATE accounts SET website_url = @url WHERE id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, url }, cancellationToken: ct)) > 0;
    }

    public async Task<int> CountTransactionsAsync(long accountId, CancellationToken ct)
    {
        const string sql = "SELECT COUNT(*) FROM transactions WHERE account_id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
    }

    public async Task<bool> DeleteAsync(long accountId, CancellationToken ct)
    {
        // Every table with an account_id declares ON DELETE CASCADE (and the factory turns foreign keys on),
        // so this one statement removes all of the account's records, atomically.
        const string sql = "DELETE FROM accounts WHERE id = @accountId;";

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId }, cancellationToken: ct)) > 0;
    }
}

