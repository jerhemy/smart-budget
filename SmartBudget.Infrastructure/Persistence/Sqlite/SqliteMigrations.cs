using System.Data;
using Dapper;

namespace SmartBudget.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Ordered schema changes tracked with <c>PRAGMA user_version</c>. schema.sql only runs when a database file
/// is first created, so anything added later lives here and is applied to new and existing databases alike.
/// </summary>
public static class SqliteMigrations
{
    private static readonly (int Version, Action<IDbConnection, IDbTransaction> Apply)[] Steps =
    [
        (1, AddCategories),
        (2, AddBudgets),
        (3, AddInitialBalanceCategory),
        (4, AddRecurringAmountOverride),
        (5, AddBusinessCategories),
        (6, AddAccountKind),
        (7, AddCreditLimit),
        (8, AddAccountWebsite),
    ];

    public static int LatestVersion => Steps[^1].Version;

    public static void Apply(IDbConnection conn)
    {
        var current = conn.ExecuteScalar<long>("PRAGMA user_version;");
        foreach (var (version, apply) in Steps.Where(s => s.Version > current))
        {
            using var tx = conn.BeginTransaction();
            apply(conn, tx);
            conn.Execute($"PRAGMA user_version = {version};", transaction: tx);
            tx.Commit();
        }
    }

    // ---------------- v1: categories, merchant rules, per-transaction category ----------------

    private static void AddCategories(IDbConnection conn, IDbTransaction tx)
    {
        conn.Execute("""
            CREATE TABLE IF NOT EXISTS category_groups (
                id              INTEGER PRIMARY KEY,
                code            TEXT    NOT NULL UNIQUE,
                name            TEXT    NOT NULL,
                sort_order      INTEGER NOT NULL DEFAULT 0,
                is_system       INTEGER NOT NULL DEFAULT 1,
                is_active       INTEGER NOT NULL DEFAULT 1,
                created_utc     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            CREATE TABLE IF NOT EXISTS categories (
                id              INTEGER PRIMARY KEY,
                group_id        INTEGER NOT NULL,
                name            TEXT    NOT NULL,
                sort_order      INTEGER NOT NULL DEFAULT 0,
                is_active       INTEGER NOT NULL DEFAULT 1,
                created_utc     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                CONSTRAINT fk_categories_group FOREIGN KEY (group_id) REFERENCES category_groups(id) ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_group_name_nocase ON categories(group_id, name COLLATE NOCASE);
            CREATE TABLE IF NOT EXISTS recurring_preferences (
                account_id   INTEGER NOT NULL,
                series_key   TEXT    NOT NULL,
                included     INTEGER NOT NULL DEFAULT 1,
                updated_utc  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
                PRIMARY KEY (account_id, series_key),
                FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE,
                CHECK (included IN (0,1))
            );
            """, transaction: tx);

        AddColumnIfMissing(conn, tx, "category_groups", "kind", "TEXT NOT NULL DEFAULT 'Expense'");
        AddColumnIfMissing(conn, tx, "categories", "code", "TEXT NULL");
        // The old transactions.category TEXT column is left alone (fixes.md F-B13); this is the real link.
        AddColumnIfMissing(conn, tx, "transactions", "category_id", "INTEGER NULL REFERENCES categories(id) ON DELETE SET NULL");

        conn.Execute("""
            CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_code ON categories(code) WHERE code IS NOT NULL;
            CREATE INDEX IF NOT EXISTS ix_transactions_category ON transactions(category_id);

            -- "Always categorize this merchant as …" (key = LedgerAnalytics.MerchantKey of the description)
            CREATE TABLE IF NOT EXISTS category_rules (
                merchant_key  TEXT    PRIMARY KEY,
                category_id   INTEGER NOT NULL REFERENCES categories(id) ON DELETE CASCADE,
                created_utc   TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );

            INSERT OR IGNORE INTO category_groups (code, name, sort_order, is_system) VALUES
              ('INCOME',    'Income',                   5, 1),
              ('HOUSING',   'Housing',                 10, 1),
              ('TRANSPORT', 'Transportation',          20, 1),
              ('FOOD',      'Food',                    30, 1),
              ('UTILITIES', 'Utilities',               40, 1),
              ('HEALTH',    'Healthcare',              50, 1),
              ('DEBT',      'Debt Payments',           60, 1),
              ('SAVINGS',   'Savings & Investments',   70, 1),
              ('LIFESTYLE', 'Lifestyle',               80, 1),
              ('TRANSFERS', 'Transfers',               90, 1);

            UPDATE category_groups SET kind = 'Income'   WHERE code = 'INCOME';
            UPDATE category_groups SET kind = 'Transfer' WHERE code IN ('SAVINGS', 'TRANSFERS');
            """, transaction: tx);

        var sort = 0;
        foreach (var (group, code, name) in SeedCategories)
        {
            conn.Execute("""
                INSERT OR IGNORE INTO categories (group_id, code, name, sort_order)
                SELECT id, @code, @name, @sort FROM category_groups WHERE code = @group;
                """, new { group, code, name, sort = sort += 10 }, tx);
        }
    }

    // ---------------- v2: monthly budgets per category ----------------

    private static void AddBudgets(IDbConnection conn, IDbTransaction tx) =>
        conn.Execute("""
            -- One standing monthly amount per expense category.
            CREATE TABLE IF NOT EXISTS budgets (
                category_id   INTEGER PRIMARY KEY REFERENCES categories(id) ON DELETE CASCADE,
                amount_cents  INTEGER NOT NULL CHECK (amount_cents >= 0),
                updated_utc   TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
            );
            """, transaction: tx);

    // ---------------- v3: "Initial Balance" category ----------------

    private static void AddInitialBalanceCategory(IDbConnection conn, IDbTransaction tx) =>
        conn.Execute("""
            -- Adopt a category of that name if the user already added one to Transfers (names are unique per group).
            UPDATE categories SET code = 'XFER_INITIAL', is_active = 1
            WHERE code IS NULL AND name = 'Initial Balance' COLLATE NOCASE
              AND group_id = (SELECT id FROM category_groups WHERE code = 'TRANSFERS');

            INSERT OR IGNORE INTO categories (group_id, code, name, sort_order)
            SELECT id, 'XFER_INITIAL', 'Initial Balance', 470 FROM category_groups WHERE code = 'TRANSFERS';
            """, transaction: tx);

    /// <summary>System categories. Codes are stable: the built-in rules refer to them.</summary>
    public static readonly (string Group, string Code, string Name)[] SeedCategories =
    [
        ("INCOME", "INC_PAYCHECK", "Paycheck"),
        ("INCOME", "INC_INTEREST", "Interest"),
        ("INCOME", "INC_REFUND", "Refunds & Reimbursements"),
        ("INCOME", "INC_OTHER", "Other Income"),

        ("HOUSING", "HOUSING_RENT", "Rent & Mortgage"),
        ("HOUSING", "HOUSING_INSURANCE", "Insurance"),
        ("HOUSING", "HOUSING_IMPROVE", "Home Improvement"),
        ("HOUSING", "HOUSING_HOA", "HOA Fees"),
        ("HOUSING", "HOUSING_TAX", "Taxes"),

        ("TRANSPORT", "AUTO_LOAN", "Auto Loan"),
        ("TRANSPORT", "AUTO_FUEL", "Gas & Fuel"),
        ("TRANSPORT", "AUTO_INSURANCE", "Auto Insurance"),
        ("TRANSPORT", "AUTO_SERVICE", "Auto Service & Parts"),
        ("TRANSPORT", "AUTO_REG", "Registration & DMV"),
        ("TRANSPORT", "AUTO_PARKING", "Parking & Tolls"),
        ("TRANSPORT", "AUTO_RIDE", "Rideshare & Transit"),

        ("FOOD", "FOOD_GROCERIES", "Groceries"),
        ("FOOD", "FOOD_RESTAURANTS", "Restaurants"),
        ("FOOD", "FOOD_FAST", "Fast Food"),
        ("FOOD", "FOOD_COFFEE", "Coffee Shops"),
        ("FOOD", "FOOD_DELIVERY", "Food Delivery"),

        ("UTILITIES", "UTIL_POWER", "Electric & Gas"),
        ("UTILITIES", "UTIL_WATER", "Water & Trash"),
        ("UTILITIES", "UTIL_PHONE", "Phone"),
        ("UTILITIES", "UTIL_INTERNET", "Internet & TV"),

        ("HEALTH", "HEALTH_MEDICAL", "Medical & Dental"),
        ("HEALTH", "HEALTH_PHARMACY", "Pharmacy"),
        ("HEALTH", "HEALTH_INSURANCE", "Health Insurance"),
        ("HEALTH", "HEALTH_FITNESS", "Fitness"),

        ("DEBT", "DEBT_CREDIT_CARD", "Credit Card Payments"),
        ("DEBT", "DEBT_LOAN", "Loans & Financing"),

        ("SAVINGS", "SAVE_SAVINGS", "Savings"),
        ("SAVINGS", "SAVE_INVEST", "Investments"),

        ("LIFESTYLE", "LIFE_SHOPPING", "Shopping"),
        ("LIFESTYLE", "LIFE_SUBSCRIPTIONS", "Subscriptions"),
        ("LIFESTYLE", "LIFE_ENTERTAINMENT", "Entertainment"),
        ("LIFESTYLE", "LIFE_TRAVEL", "Travel"),
        ("LIFESTYLE", "LIFE_PERSONAL", "Personal Care"),
        ("LIFESTYLE", "LIFE_GIFTS", "Gifts & Donations"),
        ("LIFESTYLE", "LIFE_P2P", "Payments to People"),
        ("LIFESTYLE", "LIFE_EDUCATION", "Education"),
        ("LIFESTYLE", "LIFE_KIDS", "Kids"),
        ("LIFESTYLE", "LIFE_PETS", "Pets"),
        ("LIFESTYLE", "LIFE_FEES", "Fees & Charges"),
        ("LIFESTYLE", "LIFE_CASH", "Cash & ATM"),

        ("TRANSFERS", "XFER_INTERNAL", "Transfers Between Accounts"),
        ("TRANSFERS", "XFER_INITIAL", "Initial Balance"),

        // Added in v5. No built-in keyword rules point here: whether a purchase is personal or business
        // depends on the person, so these are assigned by hand or with a merchant rule.
        (BusinessGroup, "BIZ_SUPPLIES", "Office Supplies & Equipment"),
        (BusinessGroup, "BIZ_SOFTWARE", "Software & Subscriptions"),
        (BusinessGroup, "BIZ_ADVERTISING", "Advertising & Marketing"),
        (BusinessGroup, "BIZ_TRAVEL", "Business Travel"),
        (BusinessGroup, "BIZ_MEALS", "Business Meals"),
        (BusinessGroup, "BIZ_VEHICLE", "Vehicle & Mileage"),
        (BusinessGroup, "BIZ_SERVICES", "Professional Services"),
        (BusinessGroup, "BIZ_CONTRACTORS", "Contractors & Payroll"),
        (BusinessGroup, "BIZ_INSURANCE", "Business Insurance"),
        (BusinessGroup, "BIZ_RENT", "Rent & Utilities"),
        (BusinessGroup, "BIZ_SHIPPING", "Shipping & Postage"),
        (BusinessGroup, "BIZ_TAXES", "Taxes & Licenses"),
        (BusinessGroup, "BIZ_FEES", "Bank & Processing Fees"),
        (BusinessGroup, "BIZ_EDUCATION", "Training & Education"),
        (BusinessGroup, "BIZ_OTHER", "Other Business Expenses"),
    ];

    // ---------------- v6: the user's choice of account kind (bank / credit card) ----------------

    /// <summary>Null means "follow the statement type"; otherwise the name of an AccountKind.</summary>
    private static void AddAccountKind(IDbConnection conn, IDbTransaction tx) =>
        AddColumnIfMissing(conn, tx, "accounts", "kind", "TEXT NULL");

    // ---------------- v7: credit limit of a credit card account ----------------

    private static void AddCreditLimit(IDbConnection conn, IDbTransaction tx) =>
        AddColumnIfMissing(conn, tx, "accounts", "credit_limit_cents", "INTEGER NULL");

    // ---------------- v8: the bank's website for an account ----------------

    private static void AddAccountWebsite(IDbConnection conn, IDbTransaction tx) =>
        AddColumnIfMissing(conn, tx, "accounts", "website_url", "TEXT NULL");

    // ---------------- v5: "Business" expense group ----------------

    public const string BusinessGroup = "BUSINESS";

    private static void AddBusinessCategories(IDbConnection conn, IDbTransaction tx)
    {
        // An expense group (the default kind), listed after Lifestyle (80) and before Transfers (90).
        conn.Execute("""
            INSERT OR IGNORE INTO category_groups (code, name, sort_order, is_system)
            VALUES (@BusinessGroup, 'Business', 85, 1);
            """, new { BusinessGroup }, tx);

        var sort = 500;
        foreach (var (_, code, name) in SeedCategories.Where(c => c.Group == BusinessGroup))
        {
            conn.Execute("""
                INSERT OR IGNORE INTO categories (group_id, code, name, sort_order)
                SELECT id, @code, @name, @sort FROM category_groups WHERE code = @BusinessGroup;
                """, new { BusinessGroup, code, name, sort = sort += 10 }, tx);
        }
    }

    /// <summary>The amount the user wants a recurring series forecast at, when it differs from the detected one.</summary>
    private static void AddRecurringAmountOverride(IDbConnection conn, IDbTransaction tx) =>
        AddColumnIfMissing(conn, tx, "recurring_preferences", "amount_override_cents", "INTEGER NULL");

    private static void AddColumnIfMissing(IDbConnection conn, IDbTransaction tx, string table, string column, string definition)
    {
        var columns = conn.Query<string>($"SELECT name FROM pragma_table_info('{table}');", transaction: tx);
        if (!columns.Contains(column, StringComparer.OrdinalIgnoreCase))
            conn.Execute($"ALTER TABLE {table} ADD COLUMN {column} {definition};", transaction: tx);
    }
}
