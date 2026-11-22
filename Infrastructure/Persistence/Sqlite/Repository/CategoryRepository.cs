using Dapper;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

public sealed class CategoryRepository(SqliteConnectionFactory factory) : ICategoryRepository
{
    private const string SelectCategories = """
        SELECT c.id AS Id, c.code AS Code, c.name AS Name, c.group_id AS GroupId, g.name AS GroupName,
               g.kind AS Kind, c.sort_order AS SortOrder, g.sort_order AS GroupSortOrder
        FROM categories c
        JOIN category_groups g ON g.id = c.group_id
        WHERE c.is_active = 1 AND g.is_active = 1
        """;

    public async Task<IReadOnlyList<CategoryGroup>> GetGroupsAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT id AS Id, code AS Code, name AS Name, kind AS Kind, sort_order AS SortOrder
            FROM category_groups WHERE is_active = 1 ORDER BY sort_order, name;
            """;
        using var conn = factory.CreateOpenConnection();
        var rows = await conn.QueryAsync<GroupRow>(new CommandDefinition(sql, cancellationToken: ct));
        return rows.Select(r => new CategoryGroup(r.Id, r.Code, r.Name, ParseKind(r.Kind), (int)r.SortOrder)).ToArray();
    }

    public async Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        var rows = await conn.QueryAsync<CategoryRowData>(new CommandDefinition(
            SelectCategories + " ORDER BY g.sort_order, g.name, c.sort_order, c.name;", cancellationToken: ct));
        return rows.Select(ToCategory).ToArray();
    }

    public async Task<Category> AddAsync(long groupId, string name, CancellationToken ct)
    {
        const string insert = """
            INSERT INTO categories (group_id, name, sort_order)
            VALUES (@groupId, @name, (SELECT COALESCE(MAX(sort_order), 0) + 10 FROM categories WHERE group_id = @groupId))
            RETURNING id;
            """;
        using var conn = factory.CreateOpenConnection();
        var id = await conn.ExecuteScalarAsync<long>(new CommandDefinition(insert, new { groupId, name = name.Trim() }, cancellationToken: ct));
        var row = await conn.QuerySingleAsync<CategoryRowData>(new CommandDefinition(
            SelectCategories + " AND c.id = @id;", new { id }, cancellationToken: ct));
        return ToCategory(row);
    }

    public async Task<IReadOnlyDictionary<string, long>> GetRulesAsync(CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        var rows = await conn.QueryAsync<(string Key, long CategoryId)>(new CommandDefinition(
            "SELECT merchant_key, category_id FROM category_rules;", cancellationToken: ct));
        return rows.ToDictionary(r => r.Key, r => r.CategoryId, StringComparer.Ordinal);
    }

    public async Task SetRuleAsync(string merchantKey, long? categoryId, CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        if (categoryId is null)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM category_rules WHERE merchant_key = @merchantKey;", new { merchantKey }, cancellationToken: ct));
            return;
        }

        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO category_rules (merchant_key, category_id) VALUES (@merchantKey, @categoryId)
            ON CONFLICT(merchant_key) DO UPDATE SET category_id = excluded.category_id;
            """, new { merchantKey, categoryId }, cancellationToken: ct));
    }

    public async Task SetTransactionCategoryAsync(long transactionId, long? categoryId, CancellationToken ct)
    {
        using var conn = factory.CreateOpenConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE transactions SET category_id = @categoryId WHERE id = @transactionId;",
            new { transactionId, categoryId }, cancellationToken: ct));
    }

    private static CategoryKind ParseKind(string kind) =>
        Enum.TryParse<CategoryKind>(kind, ignoreCase: true, out var k) ? k : CategoryKind.Expense;

    private static Category ToCategory(CategoryRowData r) =>
        new(r.Id, r.Code, r.Name, r.GroupId, r.GroupName, ParseKind(r.Kind), (int)r.SortOrder, (int)r.GroupSortOrder);

    private sealed class GroupRow
    {
        public long Id { get; init; }
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public string Kind { get; init; } = "Expense";
        public long SortOrder { get; init; }
    }

    private sealed class CategoryRowData
    {
        public long Id { get; init; }
        public string? Code { get; init; }
        public string Name { get; init; } = "";
        public long GroupId { get; init; }
        public string GroupName { get; init; } = "";
        public string Kind { get; init; } = "Expense";
        public long SortOrder { get; init; }
        public long GroupSortOrder { get; init; }
    }
}
