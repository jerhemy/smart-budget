using Dapper;
using SmartBudget.Domain.Abstractions.Infrastructure;

namespace SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

public sealed class BudgetRepository(SqliteConnectionFactory factory) : IBudgetRepository
{
    public async Task<IReadOnlyDictionary<long, long>> GetAllAsync(CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        var rows = await conn.QueryAsync<(long CategoryId, long AmountCents)>(new CommandDefinition(
            "SELECT category_id, amount_cents FROM budgets;", cancellationToken: ct));
        return rows.ToDictionary(r => r.CategoryId, r => r.AmountCents);
    }

    public async Task SetAsync(IReadOnlyDictionary<long, long?> budgets, CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (var (categoryId, amount) in budgets)
        {
            if (amount is null)
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM budgets WHERE category_id = @categoryId;", new { categoryId }, tx, cancellationToken: ct));
            }
            else
            {
                await conn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO budgets (category_id, amount_cents) VALUES (@categoryId, @amount)
                    ON CONFLICT(category_id) DO UPDATE SET amount_cents = excluded.amount_cents,
                        updated_utc = strftime('%Y-%m-%dT%H:%M:%fZ','now');
                    """, new { categoryId, amount = Math.Max(0, amount.Value) }, tx, cancellationToken: ct));
            }
        }
        tx.Commit();
    }
}
