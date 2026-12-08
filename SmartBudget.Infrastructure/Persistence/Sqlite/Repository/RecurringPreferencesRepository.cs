using Dapper;
using SmartBudget.Domain.Abstractions.Infrastructure;

namespace SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

public sealed class RecurringPreferencesRepository(SqliteConnectionFactory factory) : IRecurringPreferencesRepository
{
    // SqliteDbInitializer only runs schema.sql for a brand-new database file, so make sure the
    // table also exists in databases created before it was added.
    private const string EnsureTableSql = """
        CREATE TABLE IF NOT EXISTS recurring_preferences (
            account_id   INTEGER NOT NULL,
            series_key   TEXT    NOT NULL,
            included     INTEGER NOT NULL DEFAULT 1,
            amount_override_cents INTEGER NULL,
            updated_utc  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            PRIMARY KEY (account_id, series_key),
            FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE,
            CHECK (included IN (0,1))
        );
        """;

    private bool _ensured;

    private System.Data.IDbConnection Open()
    {
        var conn = factory.CreateOpenConnection();
        if (!_ensured)
        {
            conn.Execute(EnsureTableSql);
            _ensured = true;
        }
        return conn;
    }

    public async Task<IReadOnlySet<string>> GetExcludedKeysAsync(long accountId, CancellationToken ct)
    {
        const string sql = "SELECT series_key FROM recurring_preferences WHERE account_id = @accountId AND included = 0;";
        using var conn = Open();
        var keys = await conn.QueryAsync<string>(new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
        return keys.ToHashSet(StringComparer.Ordinal);
    }

    public async Task SetIncludedAsync(long accountId, string seriesKey, bool included, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO recurring_preferences (account_id, series_key, included)
            VALUES (@accountId, @seriesKey, @included)
            ON CONFLICT(account_id, series_key)
            DO UPDATE SET included = excluded.included,
                          updated_utc = strftime('%Y-%m-%dT%H:%M:%fZ','now');
            """;
        using var conn = Open();
        await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, seriesKey, included = included ? 1 : 0 }, cancellationToken: ct));
    }

    public async Task<IReadOnlyDictionary<string, long>> GetAmountOverridesAsync(long accountId, CancellationToken ct)
    {
        const string sql = """
            SELECT series_key AS Key, amount_override_cents AS AmountCents
            FROM recurring_preferences
            WHERE account_id = @accountId AND amount_override_cents IS NOT NULL;
            """;
        using var conn = Open();
        var rows = await conn.QueryAsync<(string Key, long AmountCents)>(new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
        return rows.ToDictionary(r => r.Key, r => r.AmountCents, StringComparer.Ordinal);
    }

    public async Task SetAmountOverrideAsync(long accountId, string seriesKey, long? amountCents, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO recurring_preferences (account_id, series_key, amount_override_cents)
            VALUES (@accountId, @seriesKey, @amountCents)
            ON CONFLICT(account_id, series_key)
            DO UPDATE SET amount_override_cents = excluded.amount_override_cents,
                          updated_utc = strftime('%Y-%m-%dT%H:%M:%fZ','now');
            """;
        using var conn = Open();
        await conn.ExecuteAsync(new CommandDefinition(sql, new { accountId, seriesKey, amountCents }, cancellationToken: ct));
    }
}
