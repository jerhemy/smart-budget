using Dapper;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Models;
using SmartBudget.Domain.Transactions;
using System.Security.Cryptography;
using System.Text;

namespace SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

public sealed class TransactionRepository(SqliteConnectionFactory factory) : ITransactionRepository
{
    public async Task<bool> AddAsync(long accountId, DateOnly date, string title, string? memo, decimal amount, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO transactions
            (account_id, txn_date, description, memo, amount_cents)
            VALUES
            (@accountId, @date, @description, @memo, @amountCents);
            """;

        long amountCents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

        using var conn = factory.CreateOpenConnection();
        var rows = await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    accountId,
                    date = date.ToString("yyyy-MM-dd"),
                    description = title,
                    memo = string.IsNullOrWhiteSpace(memo) ? null : memo,
                    amountCents
                },
                cancellationToken: ct));
        return rows == 1;
    }

    public async Task<long> SaveManualAsync(long? transactionId, long accountId, DateOnly date, string description,
        string? memo, decimal amount, long? categoryId, CancellationToken ct)
    {
        const string insert = """
            INSERT INTO transactions (account_id, txn_date, description, memo, amount_cents, category_id)
            VALUES (@accountId, @date, @description, @memo, @amountCents, @categoryId)
            RETURNING id;
            """;
        const string update = """
            UPDATE transactions
            SET txn_date = @date, description = @description, memo = @memo,
                amount_cents = @amountCents, category_id = @categoryId
            WHERE id = @id;
            """;

        var args = new
        {
            id = transactionId,
            accountId,
            date = date.ToString("yyyy-MM-dd"),
            description,
            memo = string.IsNullOrWhiteSpace(memo) ? null : memo,
            amountCents = ToCents(amount),
            categoryId,
        };

        using var conn = factory.CreateOpenConnection();
        if (transactionId is null)
            return await conn.ExecuteScalarAsync<long>(new CommandDefinition(insert, args, cancellationToken: ct));

        var rows = await conn.ExecuteAsync(new CommandDefinition(update, args, cancellationToken: ct));
        if (rows != 1)
            throw new InvalidOperationException($"Transaction {transactionId} not found.");
        return transactionId.Value;
    }

    public async Task<bool> DeleteByIdAsync(long transactionId, CancellationToken ct)
    {
        const string sql = """
            DELETE FROM transactions
            WHERE id = @transactionId;
            """;

        using var conn = factory.CreateOpenConnection();
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new { transactionId }, cancellationToken: ct));
        return rows == 1;
    }

    public async Task<bool> DeleteByAccountIdAsync(long accountId, CancellationToken ct)
    {
        const string sql = """
            DELETE FROM transactions
            WHERE account_id = @accountId;
            """;

        using var conn = factory.CreateOpenConnection();
        var rows = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
        return rows > 0;
    }

    public async Task<bool> UpsertTransaction(long? transactionId, long accountId, DateOnly date, string title, string description, decimal amount, CancellationToken ct)
    {
        if (transactionId.HasValue)
        {
            const string sqlUpdate = """
                UPDATE transactions
                SET txn_date = @date,
                    description = @title,
                    memo = @description,
                    amount_cents = @amountCents
                    
                WHERE id = @id;
                """;
            var amountCents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
            using var conn = factory.CreateOpenConnection();
            var rows = await conn.ExecuteAsync(
                new CommandDefinition(
                    sqlUpdate,
                    new
                    {
                        id = transactionId.Value,
                        date = date.ToString("yyyy-MM-dd"),
                        title,
                        description,
                        amountCents
                    },
                    cancellationToken: ct));
            return rows == 1;
        }
        else
        {
            return await AddAsync(accountId, date, title, description, amount, ct);
        }
    }

    public Task<bool> UpsertTransactionAsync(long? transactionId, long accountId, DateOnly date, string title, string description,
        decimal amount, string type, CancellationToken ct)
    {
        return UpsertTransaction(transactionId, accountId, date, title, description, amount, ct);
    }

    public async Task<TransactionRow?> GetByIdAsync(long transactionId, CancellationToken ct)
    {
        const string sql = """
            SELECT id, txn_date, description, memo, amount_cents, source, category_id
            FROM transactions
            WHERE id = @transactionId;
            """;

        using var conn = factory.CreateOpenConnection();
        var r = await conn.QuerySingleOrDefaultAsync<dynamic>(
            new CommandDefinition(sql, new { transactionId }, cancellationToken: ct));

        if (r is null) return null;

        return new TransactionRow(
            Id: (long)r.id,
            Date: DateOnly.Parse((string)r.txn_date),
            Description: (string)r.description,
            Memo: (string)(r.memo ?? ""),
            AmountCents: (long)r.amount_cents,
            Source: (string)(r.source ?? "Manual"),
            CategoryId: (long?)r.category_id
        );
    }

    public async Task<DateOnly?> GetLastPostedDateAsync(long accountId, CancellationToken ct)
    {
        const string sql = """
            SELECT COALESCE(
                (SELECT MAX(txn_date) FROM transactions WHERE account_id = @accountId AND source <> 'Manual'),
                (SELECT MAX(txn_date) FROM transactions WHERE account_id = @accountId));
            """;

        using var conn = factory.CreateOpenConnection();
        var value = await conn.ExecuteScalarAsync<string?>(new CommandDefinition(sql, new { accountId }, cancellationToken: ct));
        return value is null ? null : DateOnly.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<long> GetSumBeforeDateAsync(long accountId, DateOnly beforeDateExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT COALESCE(SUM(amount_cents), 0)
            FROM transactions
            WHERE account_id = @accountId
              AND txn_date < @before;
            """;

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, new
            {
                accountId,
                before = beforeDateExclusive.ToString("yyyy-MM-dd")
            }, cancellationToken: ct));
    }

    public async Task<long> GetTotal(DateOnly beforeDateExclusive, CancellationToken ct)
    {
        const string sql = """
            SELECT COALESCE(SUM(amount_cents), 0)
            FROM transactions
            WHERE txn_date < @before;
            """;

        using var conn = factory.CreateOpenConnection();
        return await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, new
            {
                before = beforeDateExclusive.ToString("yyyy-MM-dd")
            }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<TransactionRow>> GetForRangeAsync(
           long accountId,
           DateOnly startInclusive,
           DateOnly endExclusive,
           CancellationToken ct)
    {
        const string sql = """
        SELECT
            id,
            txn_date,
            description,
            memo,
            amount_cents,
            source,
            category_id
        FROM transactions
        WHERE account_id = @accountId
          AND txn_date >= @start
          AND txn_date <  @end
        ORDER BY txn_date ASC, id ASC;
        """;

        using var conn = factory.CreateOpenConnection();

        var rows = await conn.QueryAsync<dynamic>(
            new CommandDefinition(
                sql,
                new
                {
                    accountId,
                    start = startInclusive.ToString("yyyy-MM-dd"),
                    end = endExclusive.ToString("yyyy-MM-dd")
                },
                cancellationToken: ct));

        var list = new List<TransactionRow>();

        foreach (var r in rows)
        {
            try
            {
                list.Add(new TransactionRow(
                    Id: (long)r.id,
                    Date: DateOnly.Parse((string)r.txn_date),
                    Description: r.description,
                    Memo: (string)r.memo,
                    AmountCents: (long)r.amount_cents,
                    Source: (string)(r.source ?? "Manual"),
                    CategoryId: (long?)r.category_id
                ));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
            }
        }

        return list;
    }

    public async Task UpdateDateAsync(long transactionId, DateOnly newDate, CancellationToken ct)
    {
        const string sql = """
            UPDATE transactions
            SET txn_date = @date
            WHERE id = @id;
            """;

        using var conn = factory.CreateOpenConnection();

        var rows = await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    id = transactionId,
                    date = newDate.ToString("yyyy-MM-dd")
                },
                cancellationToken: ct));

        if (rows != 1)
            throw new InvalidOperationException($"Expected 1 row updated, got {rows} (transactionId={transactionId}).");
    }

    public async Task<InsertImportedResult> InsertImportedAsync(
          long accountId,
          string source,
          IReadOnlyList<ImportedTransaction> parsed,
          CancellationToken ct)
    {
        if (parsed.Count == 0)
            return new InsertImportedResult(0, 0);

        const string sql = """
        INSERT OR IGNORE INTO transactions
        (
            account_id,
            txn_date,
            description,
            memo,
            amount_cents,
            is_cleared,
            source,
            external_id,
            import_hash,
            check_number
        )
        VALUES
        (
            @AccountId,
            @TxnDate,
            @Description,
            @Memo,
            @AmountCents,
            1,
            @Source,
            @ExternalId,
            @ImportHash,
            @CheckNumber
        );
        """;

        using var conn = factory.CreateOpenConnection();
        using var tx = conn.BeginTransaction();

        var inserted = 0;
        var skipped = 0;

        foreach (var t in parsed)
        {
            ct.ThrowIfCancellationRequested();

            var description = string.IsNullOrWhiteSpace(t.Name) ? "No Description" : t.Name.Trim();
            var importHash = t.FitId is null
                ? ComputeImportHash(t.PostedDate, t.Amount, t.Name)
                : null;

            var rows = await conn.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    new
                    {
                        AccountId = accountId,
                        TxnDate = t.PostedDate.ToString("yyyy-MM-dd"),
                        Description = description,
                        Memo = t.Memo,
                        AmountCents = ToCents(t.Amount),
                        Source = source,
                        ExternalId = t.FitId,
                        ImportHash = importHash,
                        CheckNumber = t.CheckNumber
                    },
                    transaction: tx,
                    cancellationToken: ct));

            if (rows == 1) inserted++;
            else skipped++;
        }

        tx.Commit();

        return new InsertImportedResult(inserted, skipped);
    }

    public async Task<int> BulkInsertAsync(IReadOnlyList<Transaction> items, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0) return 0;

        const string sql = """
            INSERT OR IGNORE INTO transactions
            (account_id, txn_date, description, memo, amount_cents, external_id, check_number, source, type)
            VALUES
            (@accountId, @date, @description, @memo, @amount_cents, @external_id, @check_number, @source, @type);
        """;

        using var conn = factory.CreateOpenConnection();
        using var tx = conn.BeginTransaction();

        var parameters = items.Select(x => new
        {
            accountId = x.AccountId,
            date = x.TxnDate.ToString("yyyy-MM-dd"),
            description = x.Description,
            memo = x.Memo,
            amount_cents = ToCents(x.Amount),
            external_id = x.ExternalId,
            check_number = x.CheckNumber,
            source = x.Source,
            type = x.Type
        });

        var rows = await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                parameters,
                transaction: tx,
                cancellationToken: ct));

        tx.Commit();
        return rows;
    }

    private static long ToCents(decimal amount) => (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

    private static string ComputeImportHash(DateOnly postedDate, decimal amount, string? name)
    {
        var input = $"{postedDate:yyyy-MM-dd}|{amount}|{name}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
