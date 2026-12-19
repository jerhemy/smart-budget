using Dapper;
using SmartBudget.Application;
using SmartBudget.Domain.Models;
using SmartBudget.Infrastructure.Persistence.Sqlite;
using SmartBudget.Infrastructure.Persistence.Sqlite.Repository;

namespace SmartBudget.Tests;

/// <summary>Runs against a real SQLite file built from the embedded schema.</summary>
public sealed class SqliteRepositoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sb-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;
    private readonly TransactionRepository _transactions;
    private readonly AccountRepository _accounts;

    public SqliteRepositoryTests()
    {
        Directory.CreateDirectory(_dir);
        var settings = new AppSettings { DataDirectory = _dir };
        _factory = new SqliteConnectionFactory(settings);
        new SqliteDbInitializer(_factory, settings).Initialize();
        _transactions = new TransactionRepository(_factory);
        _accounts = new AccountRepository(_factory);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    [Fact]
    public async Task Deleting_an_account_removes_all_its_records_and_only_its_records()
    {
        var doomed = await _accounts.CreateForImportAsync("Checking", "BANK|1|7|CHECKING", default);
        var kept = await _accounts.CreateForImportAsync("Savings", "BANK|1|8|SAVINGS", default);

        using var conn = _factory.CreateOpenConnection();
        foreach (var id in new[] { doomed.Id, kept.Id })
        {
            conn.Execute("""
                INSERT INTO statement_imports (id, account_id, source_kind, source_file_name, file_ext, stored_rel_path, source_file_sha256)
                VALUES (@id, @id, 'qfx', 'a.qfx', '.qfx', 'a.qfx', 'hash');
                INSERT INTO statement_anchors (id, account_id, anchor_date, balance_cents, import_id) VALUES (@id, @id, '2025-01-31', 100, @id);
                INSERT INTO transactions (account_id, txn_date, description, amount_cents, import_id, anchor_id) VALUES (@id, '2025-01-31', 'x', 100, @id, @id);
                INSERT INTO transactions_alias (account_id, original_description, alias) VALUES (@id, 'x', 'y');
                INSERT INTO recurring (account_id, description, amount_cents, start_date) VALUES (@id, 'x', 100, '2025-01-01');
                INSERT INTO recurring_preferences (account_id, series_key) VALUES (@id, 'x');
                INSERT INTO reminders (account_id, description, amount_cents, frequency_days, start_date) VALUES (@id, 'x', 100, 30, '2025-01-01');
                """, new { id });
        }

        // Discovered from the database, so a new account table fails here until it is seeded above and cascades.
        var tables = conn.Query<string>("""
            SELECT m.name FROM sqlite_master m JOIN pragma_table_info(m.name) c
            WHERE m.type = 'table' AND c.name = 'account_id';
            """).ToList();
        Assert.NotEmpty(tables);
        long Rows(string table, long id) => conn.ExecuteScalar<long>($"SELECT COUNT(*) FROM {table} WHERE account_id = @id;", new { id });

        Assert.All(tables, table => Assert.Equal(1, Rows(table, doomed.Id)));
        Assert.Equal(1, await _accounts.CountTransactionsAsync(doomed.Id, default));

        Assert.True(await _accounts.DeleteAsync(doomed.Id, default));

        Assert.Null(await _accounts.GetByIdAsync(doomed.Id, default));
        Assert.NotNull(await _accounts.GetByIdAsync(kept.Id, default));
        Assert.All(tables, table => Assert.Equal(0, Rows(table, doomed.Id)));
        Assert.All(tables, table => Assert.Equal(1, Rows(table, kept.Id)));
        Assert.Empty(conn.Query("PRAGMA foreign_key_check;"));
    }

    [Fact]
    public async Task A_renamed_account_keeps_its_label_and_still_matches_its_statements()
    {
        const string key = "BANK|1|11|CHECKING";
        var account = await _accounts.CreateForImportAsync("CHECKING - *****6789", key, default);

        Assert.True(await _accounts.RenameAsync(account.Id, "Joint Checking", default));
        Assert.False(await _accounts.RenameAsync(999, "Nobody", default));

        var found = await _accounts.GetByExternalKeyAsync(key, default);
        Assert.Equal((account.Id, "Joint Checking"), (found!.Id, found.Name));
    }

    [Fact]
    public async Task The_original_name_of_an_account_survives_a_rename()
    {
        var original = Domain.Accounts.Account.ImportName("CHECKING", "123456789");
        Assert.Equal("CHECKING - *****6789", original);
        var created = await _accounts.CreateForImportAsync(original, "BANK|111|123456789|CHECKING", default);
        Assert.Equal((original, false), (created.OriginalName, created.IsRenamed));

        await _accounts.RenameAsync(created.Id, "Joint Checking", default);

        // Every way of loading an account carries it.
        var byId = await _accounts.GetByIdAsync(created.Id, default);
        var listed = Assert.Single(await _accounts.GetAllAsync(default));
        Assert.All(new[] { byId!, listed }, a => Assert.Equal(("Joint Checking", original, true), (a.Name, a.OriginalName, a.IsRenamed)));
    }

    [Theory]
    [InlineData("CC||4111111111111111|CREDITCARD", true)]
    [InlineData("BANK|111|555000111|CREDITLINE", true)]   // a line of credit arrives as a bank statement
    [InlineData("BANK|111|555000111|creditline", true)]
    [InlineData("BANK|111|789|CHECKING", false)]
    [InlineData("BANK|111|789|SAVINGS", false)]
    [InlineData("BANK|111|789|MONEYMRKT", false)]
    [InlineData(null, false)]                              // not created by an import
    [InlineData("garbage", false)]
    public void Credit_cards_and_lines_of_credit_are_recognised_from_the_bank_identity(string? externalKey, bool isCard)
    {
        var account = new Domain.Accounts.Account { Name = "Mine", CurrencyCode = "USD", ExternalKey = externalKey };
        Assert.Equal(isCard, account.IsCreditCard);
        Assert.Null(account.KindOverride);
    }

    [Fact]
    public async Task The_users_choice_of_account_kind_overrides_the_statement_type_until_cleared()
    {
        var line = await _accounts.CreateForImportAsync("CREDITLINE - *****0111", "BANK|111|555000111|CREDITLINE", default);
        var checking = await _accounts.CreateForImportAsync("CHECKING - *****6789", "BANK|111|123456789|CHECKING", default);
        Assert.True(line.IsCreditCard);
        Assert.False(checking.IsCreditCard);

        Assert.True(await _accounts.SetKindAsync(line.Id, Domain.Accounts.AccountKind.Bank, default));
        Assert.True(await _accounts.SetKindAsync(checking.Id, Domain.Accounts.AccountKind.CreditCard, default));
        Assert.False(await _accounts.SetKindAsync(999, Domain.Accounts.AccountKind.Bank, default));

        var all = await _accounts.GetAllAsync(default);
        Assert.False(all.Single(a => a.Id == line.Id).IsCreditCard);
        Assert.True(all.Single(a => a.Id == checking.Id).IsCreditCard);
        Assert.True((await _accounts.GetByExternalKeyAsync("BANK|111|123456789|CHECKING", default))!.IsCreditCard);

        // Clearing the choice goes back to what the statements say.
        Assert.True(await _accounts.SetKindAsync(line.Id, null, default));
        var cleared = await _accounts.GetByIdAsync(line.Id, default);
        Assert.Null(cleared!.KindOverride);
        Assert.True(cleared.IsCreditCard);
    }

    [Fact]
    public async Task A_card_added_by_hand_keeps_its_balance_and_limit_and_matches_no_statement()
    {
        var first = await _accounts.CreateManualAsync("Store card", Domain.Accounts.AccountKind.CreditCard, -125_050, 300_000, default);
        var second = await _accounts.CreateManualAsync("Travel card", Domain.Accounts.AccountKind.CreditCard, 0, null, default);

        var saved = (await _accounts.GetByIdAsync(first.Id, default))!;
        Assert.Equal("Store card", saved.Name);
        Assert.True(saved.IsCreditCard);
        Assert.Equal(-125_050, saved.OpeningBalanceCents);
        Assert.Equal(300_000, saved.EffectiveCreditLimitCents);
        Assert.Null(saved.ExternalKey);

        // A charge card is a card, with no limit even if one was once stored.
        var charge = await _accounts.CreateManualAsync("Charge", Domain.Accounts.AccountKind.ChargeCard, -40_000, null, default);
        await _accounts.SetCreditLimitAsync(charge.Id, 900_000, default);
        charge = (await _accounts.GetByIdAsync(charge.Id, default))!;
        Assert.True(charge.IsCreditCard);
        Assert.True(charge.IsChargeCard);
        Assert.Null(charge.EffectiveCreditLimitCents);

        // Two cards without a bank identity sit side by side.
        Assert.NotEqual(first.Id, second.Id);
        Assert.Null(second.EffectiveCreditLimitCents);
    }

    [Fact]
    public async Task A_website_is_kept_per_account_and_can_be_removed()
    {
        var checking = await _accounts.CreateForImportAsync("CHECKING - *****6789", "BANK|111|123456789|CHECKING", default);
        Assert.Null(checking.WebsiteUrl);

        Assert.True(await _accounts.SetWebsiteAsync(checking.Id, "https://bank.example.com/login", default));
        Assert.False(await _accounts.SetWebsiteAsync(999, "https://bank.example.com/", default));
        Assert.Equal("https://bank.example.com/login", (await _accounts.GetAllAsync(default)).Single().WebsiteUrl);

        Assert.True(await _accounts.SetWebsiteAsync(checking.Id, null, default));
        Assert.Null((await _accounts.GetByIdAsync(checking.Id, default))!.WebsiteUrl);
    }

    [Theory]
    [InlineData("bank.example.com", "https://bank.example.com/")]
    [InlineData("  www.bank.example.com/login?next=statements ", "https://www.bank.example.com/login?next=statements")]
    [InlineData("http://bank.example.com", "http://bank.example.com/")]
    [InlineData("HTTPS://Bank.Example.com/Path", "https://bank.example.com/Path")]
    [InlineData("", null)]
    [InlineData("my bank", null)]
    [InlineData("localhost", null)]
    [InlineData("file:///C:/Windows/notepad.exe", null)]
    [InlineData("javascript://bank.example.com/%0Aalert(1)", null)]
    [InlineData("C:\\Windows\\notepad.exe", null)]
    public void Only_web_addresses_are_accepted_as_a_website(string typed, string? expected) =>
        Assert.Equal(expected, Domain.Accounts.Account.NormalizeWebsite(typed));

    [Fact]
    public async Task A_credit_limit_is_kept_per_account_and_only_counts_on_a_credit_card()
    {
        var line = await _accounts.CreateForImportAsync("CREDITLINE - *****0111", "BANK|111|555000111|CREDITLINE", default);
        var checking = await _accounts.CreateForImportAsync("CHECKING - *****6789", "BANK|111|123456789|CHECKING", default);
        Assert.Null(line.CreditLimitCents);

        Assert.True(await _accounts.SetCreditLimitAsync(line.Id, 500_000, default));
        Assert.True(await _accounts.SetCreditLimitAsync(checking.Id, 100_000, default));
        Assert.False(await _accounts.SetCreditLimitAsync(999, 100_000, default));

        var all = await _accounts.GetAllAsync(default);
        Assert.Equal(500_000, all.Single(a => a.Id == line.Id).EffectiveCreditLimitCents);
        Assert.Null(all.Single(a => a.Id == checking.Id).EffectiveCreditLimitCents); // a bank account has no limit

        // Treated as a bank account, the limit stops applying; it comes back with the card.
        await _accounts.SetKindAsync(line.Id, Domain.Accounts.AccountKind.Bank, default);
        Assert.Null((await _accounts.GetByIdAsync(line.Id, default))!.EffectiveCreditLimitCents);
        await _accounts.SetKindAsync(line.Id, null, default);
        Assert.Equal(500_000, (await _accounts.GetByIdAsync(line.Id, default))!.EffectiveCreditLimitCents);

        Assert.True(await _accounts.SetCreditLimitAsync(line.Id, null, default));
        Assert.Null((await _accounts.GetByIdAsync(line.Id, default))!.CreditLimitCents);
    }

    [Fact]
    public void Available_credit_is_the_limit_less_what_is_owed()
    {
        var card = new SmartBudget.Application.Dashboard.AccountOverview(1, "Card", -67_794, 0, null, [])
        {
            IsCreditCard = true,
            CreditLimitCents = 500_000,
        };
        Assert.Equal(432_206, card.AvailableCreditCents);
        Assert.Null((card with { CreditLimitCents = null }).AvailableCreditCents);
        Assert.Equal(-10_000, (card with { BalanceCents = -510_000 }).AvailableCreditCents); // over the limit
    }

    [Theory]
    [InlineData("CC||4111111111111111|CREDITCARD", "CREDITCARD - ************1111")]
    [InlineData("BANK|111|789|SAVINGS", "SAVINGS - 789")] // short numbers aren't masked
    [InlineData(null, null)]                              // not created by an import
    [InlineData("garbage", null)]
    public void Original_name_is_rebuilt_from_the_bank_identity(string? externalKey, string? expected)
    {
        var account = new Domain.Accounts.Account { Name = "Mine", CurrencyCode = "USD", ExternalKey = externalKey };
        Assert.Equal(expected, account.OriginalName);
        Assert.Equal(expected is not null, account.IsRenamed);
    }

    [Fact]
    public async Task Deleting_a_missing_account_changes_nothing()
    {
        await _accounts.CreateForImportAsync("Checking", "BANK|1|9|CHECKING", default);

        Assert.False(await _accounts.DeleteAsync(999, default));
        Assert.Single(await _accounts.GetAllAsync(default));
    }

    [Fact]
    public async Task A_deleted_account_can_be_imported_again()
    {
        const string key = "BANK|1|10|CHECKING";
        ImportedTransaction[] statement = [new(new DateOnly(2025, 1, 31), -10m, "F1", "COFFEE", null, null, "DEBIT")];

        var first = await _accounts.CreateForImportAsync("Checking", key, default);
        await _transactions.InsertImportedAsync(first.Id, "Qfx", statement, default);
        await _accounts.DeleteAsync(first.Id, default);

        var again = await _accounts.CreateForImportAsync("Checking", key, default);
        Assert.Equal(1, (await _transactions.InsertImportedAsync(again.Id, "Qfx", statement, default)).Inserted);
    }

    [Fact]
    public async Task Last_posted_date_prefers_imported_rows_over_manual_ones()
    {
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|2|CHECKING", default);
        Assert.Null(await _transactions.GetLastPostedDateAsync(account.Id, default));

        await _transactions.UpsertTransactionAsync(null, account.Id, new DateOnly(2025, 3, 1), "Cash", "", -5m, "manual", default);
        Assert.Equal(new DateOnly(2025, 3, 1), await _transactions.GetLastPostedDateAsync(account.Id, default));

        await _transactions.InsertImportedAsync(account.Id, "Qfx",
            [new ImportedTransaction(new DateOnly(2025, 1, 31), -10m, "F1", "COFFEE", null, null, "DEBIT")], default);
        Assert.Equal(new DateOnly(2025, 1, 31), await _transactions.GetLastPostedDateAsync(account.Id, default));
    }

    [Fact]
    public async Task Manual_transaction_keeps_description_and_memo_on_add_and_edit()
    {
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|3|CHECKING", default);
        var date = new DateOnly(2025, 5, 5);

        await _transactions.UpsertTransactionAsync(null, account.Id, date, "Coffee", "with Sam", -4.75m, "manual", default);
        var added = Assert.Single(await _transactions.GetForRangeAsync(account.Id, date, date.AddDays(1), default));
        Assert.Equal(("Coffee", "with Sam", -475L), (added.Description, added.Memo, added.AmountCents));

        await _transactions.UpsertTransactionAsync(added.Id, account.Id, date, "Coffee beans", "with Sam", -12m, "manual", default);
        var edited = await _transactions.GetByIdAsync(added.Id, default);
        Assert.Equal(("Coffee beans", "with Sam", -1200L), (edited!.Description, edited.Memo, edited.AmountCents));
    }

    [Fact]
    public async Task Migrations_seed_categories_and_are_safe_to_run_again()
    {
        new SqliteDbInitializer(_factory, new AppSettings { DataDirectory = _dir }).Initialize(); // second run

        var repo = new CategoryRepository(_factory);
        var all = await repo.GetAllAsync(default);
        Assert.Equal(SqliteMigrations.SeedCategories.Length, all.Count);
        Assert.Contains(all, c => c.Code == "FOOD_GROCERIES" && c.GroupName == "Food" && c.Kind == Domain.Categories.CategoryKind.Expense);
        Assert.Contains(all, c => c.Code == "INC_PAYCHECK" && c.Kind == Domain.Categories.CategoryKind.Income);
        Assert.Contains(all, c => c.Code == "SAVE_SAVINGS" && c.Kind == Domain.Categories.CategoryKind.Transfer);
    }

    [Fact]
    public async Task Version_4_databases_gain_the_business_expense_group_and_keep_their_data()
    {
        var repo = new CategoryRepository(_factory);
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|12|CHECKING", default);
        var groceries = (await repo.GetAllAsync(default)).Single(c => c.Code == "FOOD_GROCERIES").Id;
        long transactionId;

        using (var conn = _factory.CreateOpenConnection())
        {
            // Back to how a database looked before the Business group existed, with some of the user's data in it.
            conn.Execute("""
                DELETE FROM categories WHERE group_id = (SELECT id FROM category_groups WHERE code = 'BUSINESS');
                DELETE FROM category_groups WHERE code = 'BUSINESS';
                PRAGMA user_version = 4;
                """);
            transactionId = conn.ExecuteScalar<long>("""
                INSERT INTO transactions (account_id, txn_date, description, amount_cents, category_id)
                VALUES (@account, '2025-07-01', 'KROGER', -5000, @groceries) RETURNING id;
                """, new { account = account.Id, groceries });

            SqliteMigrations.Apply(conn);
            SqliteMigrations.Apply(conn); // and nothing is duplicated by a second run

            Assert.Equal(groceries, conn.ExecuteScalar<long>(
                "SELECT category_id FROM transactions WHERE id = @transactionId;", new { transactionId }));
        }

        var all = await repo.GetAllAsync(default);
        Assert.Equal(SqliteMigrations.SeedCategories.Length, all.Count);

        var business = all.Where(c => c.GroupName == "Business").ToArray();
        Assert.Equal(SqliteMigrations.SeedCategories.Count(c => c.Group == SqliteMigrations.BusinessGroup), business.Length);
        Assert.All(business, c => Assert.Equal(Domain.Categories.CategoryKind.Expense, c.Kind));
        Assert.Contains(business, c => c.Code == "BIZ_SUPPLIES" && c.Name == "Office Supplies & Equipment");

        // Listed between Lifestyle and Transfers.
        var groups = (await repo.GetGroupsAsync(default)).Select(g => g.Code).ToList();
        Assert.Equal(groups.IndexOf("LIFESTYLE") + 1, groups.IndexOf("BUSINESS"));
        Assert.Equal(groups.IndexOf("BUSINESS") + 1, groups.IndexOf("TRANSFERS"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("initial balance")] // the user had already made their own
    public async Task Version_2_databases_gain_one_initial_balance_category(string? existingName)
    {
        long? existingId = null;
        using (var conn = _factory.CreateOpenConnection())
        {
            conn.Execute("DELETE FROM categories WHERE code = 'XFER_INITIAL'; PRAGMA user_version = 2;");
            if (existingName is not null)
            {
                existingId = conn.ExecuteScalar<long>("""
                    INSERT INTO categories (group_id, name) SELECT id, @existingName FROM category_groups WHERE code = 'TRANSFERS'
                    RETURNING id;
                    """, new { existingName });
            }

            SqliteMigrations.Apply(conn);
        }

        var category = Assert.Single(await new CategoryRepository(_factory).GetAllAsync(default), c => c.IsInitialBalance);
        Assert.Equal(Domain.Categories.CategoryKind.Transfer, category.Kind);
        if (existingId is not null) Assert.Equal(existingId, category.Id);
    }

    [Fact]
    public async Task Manual_save_stores_category_and_rules_round_trip()
    {
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|5|CHECKING", default);
        var repo = new CategoryRepository(_factory);
        var groceries = (await repo.GetAllAsync(default)).Single(c => c.Code == "FOOD_GROCERIES");
        var date = new DateOnly(2025, 7, 1);

        var id = await _transactions.SaveManualAsync(null, account.Id, date, "Farmers market", "cash", -25m, groceries.Id, default);
        var row = await _transactions.GetByIdAsync(id, default);
        Assert.Equal((groceries.Id, -2500L, "cash"), (row!.CategoryId!.Value, row.AmountCents, row.Memo));

        await _transactions.SaveManualAsync(id, account.Id, date, "Farmers market", null, -30m, null, default);
        Assert.Null((await _transactions.GetByIdAsync(id, default))!.CategoryId);

        await repo.SetRuleAsync("FARMERS MARKET", groceries.Id, default);
        Assert.Equal(groceries.Id, (await repo.GetRulesAsync(default))["FARMERS MARKET"]);
        await repo.SetRuleAsync("FARMERS MARKET", null, default);
        Assert.Empty(await repo.GetRulesAsync(default));

        var added = await repo.AddAsync(groceries.GroupId, "Farmers Markets", default);
        Assert.Equal("Food › Farmers Markets", added.DisplayName);
    }

    [Fact]
    public async Task Budgets_round_trip_and_migrations_reach_latest_version()
    {
        using (var conn = _factory.CreateOpenConnection())
        {
            using var cmd = ((Microsoft.Data.Sqlite.SqliteConnection)conn).CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal((long)SqliteMigrations.LatestVersion, (long)cmd.ExecuteScalar()!);
        }

        var categories = await new CategoryRepository(_factory).GetAllAsync(default);
        var groceries = categories.Single(c => c.Code == "FOOD_GROCERIES").Id;
        var dining = categories.Single(c => c.Code == "FOOD_RESTAURANTS").Id;
        var repo = new BudgetRepository(_factory);

        await repo.SetAsync(new Dictionary<long, long?> { [groceries] = 50000, [dining] = 20000 }, default);
        await repo.SetAsync(new Dictionary<long, long?> { [groceries] = 45000, [dining] = null }, default);

        Assert.Equal(new Dictionary<long, long> { [groceries] = 45000 }, await repo.GetAllAsync(default));
    }

    [Fact]
    public async Task Recurring_preferences_round_trip()
    {
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|4|CHECKING", default);
        var prefs = new RecurringPreferencesRepository(_factory);

        Assert.Empty(await prefs.GetExcludedKeysAsync(account.Id, default));
        await prefs.SetIncludedAsync(account.Id, "bill:netflix", included: false, default);
        Assert.Equal(["bill:netflix"], await prefs.GetExcludedKeysAsync(account.Id, default));
        await prefs.SetIncludedAsync(account.Id, "bill:netflix", included: true, default);
        Assert.Empty(await prefs.GetExcludedKeysAsync(account.Id, default));
    }

    [Fact]
    public async Task Recurring_amount_overrides_round_trip_independently_of_inclusion()
    {
        var account = await _accounts.CreateForImportAsync("Checking", "BANK|1|5|CHECKING", default);
        var prefs = new RecurringPreferencesRepository(_factory);

        Assert.Empty(await prefs.GetAmountOverridesAsync(account.Id, default));

        await prefs.SetAmountOverrideAsync(account.Id, "bill:electric", -15499, default);
        await prefs.SetIncludedAsync(account.Id, "bill:electric", included: false, default);
        Assert.Equal(new Dictionary<string, long> { ["bill:electric"] = -15499 }, await prefs.GetAmountOverridesAsync(account.Id, default));
        Assert.Equal(["bill:electric"], await prefs.GetExcludedKeysAsync(account.Id, default));

        await prefs.SetAmountOverrideAsync(account.Id, "bill:electric", null, default);
        Assert.Empty(await prefs.GetAmountOverridesAsync(account.Id, default));
        Assert.Equal(["bill:electric"], await prefs.GetExcludedKeysAsync(account.Id, default));
    }
}
