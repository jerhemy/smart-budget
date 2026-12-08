PRAGMA foreign_keys = ON;

-- =========================
-- Accounts
-- =========================
CREATE TABLE IF NOT EXISTS [accounts] (
    id                      INTEGER PRIMARY KEY,
    name                    TEXT    NOT NULL,
    opening_balance_cents   INTEGER NOT NULL DEFAULT 0,
    currency_code           TEXT    NOT NULL DEFAULT 'USD',
    is_active               INTEGER NOT NULL DEFAULT 1,
    created_utc             TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),

    -- OFX/QFX identity for auto-create / upsert
    -- Example: "BANK|{BANKID}|{ACCTID}|{ACCTTYPE}" or "CC||{ACCTID}|CREDITCARD"
    external_key            TEXT    NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_accounts_external_key ON accounts(external_key) WHERE external_key IS NOT NULL;

-- =========================
-- Transactions
-- Signed amount: deposits +, charges -
-- =========================
CREATE TABLE IF NOT EXISTS [transactions] (
    id                 INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id         INTEGER NOT NULL,
    txn_date           TEXT    NOT NULL,                    -- 'YYYY-MM-DD' (treat as local calendar date)
    type               INTEGER NOT NULL DEFAULT 1,          -- 1 - CHARGE, 2 - DEPOSIT, 3 - XFER
    description        TEXT    NOT NULL,
    memo               TEXT    NULL,
    category           TEXT    NULL,
    amount_cents       INTEGER NOT NULL,
    is_cleared         INTEGER NOT NULL DEFAULT 0,
    created_utc        TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    recurring_id       INTEGER NULL,                        -- FK to recurring.id when applicable

    -- Import tracking / de-dupe
    source             TEXT    NOT NULL DEFAULT 'Manual',     -- e.g. 'OFX', 'CSV', 'Manual', 'PDF'
    external_id        TEXT    NULL,                        -- OFX <FITID> when present
    import_hash        TEXT    NULL,                        -- fallback stable hash when external_id missing
    check_number       TEXT    NULL,                        -- optional: OFX <CHECKNUM> if present

    -- Link to the stored import document (PDF/QFX/CSV)
    import_id          TEXT NULL,

    -- Link to a statement anchor when this row is a synthetic reconciliation adjustment
    anchor_id          INTEGER NULL,

    FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE,
    FOREIGN KEY (import_id)  REFERENCES statement_imports(id) ON DELETE SET NULL,
    FOREIGN KEY (anchor_id)  REFERENCES statement_anchors(id) ON DELETE SET NULL
);


CREATE INDEX IF NOT EXISTS ix_transaction_account_date
ON transactions(account_id, txn_date);

CREATE INDEX IF NOT EXISTS ix_transaction_account_created
ON transactions(account_id, created_utc);

CREATE INDEX IF NOT EXISTS ix_transactions_import_id
ON transactions(import_id);

CREATE INDEX IF NOT EXISTS ix_transactions_anchor_id
ON transactions(anchor_id);

-- Best de-dupe: FITID per account + source
CREATE UNIQUE INDEX IF NOT EXISTS ux_transactions_account_source_external
ON transactions(account_id, source, external_id)
WHERE external_id IS NOT NULL AND external_id <> '';

-- Fallback de-dupe when FITID missing
CREATE UNIQUE INDEX IF NOT EXISTS ux_transactions_accounts_source_import_hash
ON transactions(account_id, source, import_hash)
WHERE import_hash IS NOT NULL;

CREATE TABLE IF NOT EXISTS [transactions_alias] (
    id                          INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id                  INTEGER NOT NULL,
    original_description        TEXT    NOT NULL,
    alias                       TEXT    NOT NULL,   

    FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE
);

-- =========================
-- Import sources (PDF/QFX/CSV)
-- =========================
CREATE TABLE IF NOT EXISTS [statement_imports] (
    id                    INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id            INTEGER NOT NULL,

    -- Source file information
    source_kind           TEXT    NOT NULL, -- 'pdf' | 'qfx' | 'csv' | 'other'
    source_file_name      TEXT    NOT NULL,
    file_ext              TEXT    NOT NULL,
    file_size_bytes       INTEGER NOT NULL DEFAULT 0,

    -- Original selection path (optional; informational only)
    original_path         TEXT    NULL,

    -- Stored path relative to the app DataDir (required)
    stored_rel_path       TEXT    NOT NULL,

    -- Content hash for dedupe + integrity
    source_file_sha256    TEXT    NOT NULL,

    imported_utc          TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    notes                TEXT    NULL,

    FOREIGN KEY(account_id) REFERENCES accounts(id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_statement_imports_account_sha
ON statement_imports(account_id, source_file_sha256);

CREATE INDEX IF NOT EXISTS ix_statement_imports_account_imported
ON statement_imports(account_id, imported_utc);

-- =========================
-- Statement balance anchors
-- =========================
CREATE TABLE IF NOT EXISTS [statement_anchors] (
    id               INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id        INTEGER NOT NULL,
    anchor_date       TEXT    NOT NULL, -- 'YYYY-MM-DD' (statement end date)
    balance_cents     INTEGER NOT NULL, -- ending balance per statement
    import_id         INTEGER NULL,     -- optional link to statement_imports
    created_utc       TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),

    FOREIGN KEY(account_id) REFERENCES accounts(id) ON DELETE CASCADE,
    FOREIGN KEY(import_id) REFERENCES statement_imports(id) ON DELETE SET NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_statement_anchors_account_date
ON statement_anchors(account_id, anchor_date);

CREATE INDEX IF NOT EXISTS ix_statement_anchors_account_date
ON statement_anchors(account_id, anchor_date);



-- Recurring transactions
-- Supports:
--  - Monthly by day-of-month (day_of_month = 1..31)
--  - Every N days (frequency_days > 0) e.g. 14 = bi-weekly, 7 = weekly, 28 = every 4 weeks
--  - (Optional) Frequency/interval model for future expansion (WEEKLY x2, MONTHLY x1, etc.)

CREATE TABLE IF NOT EXISTS [recurring] (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id          INTEGER NOT NULL,
    description         TEXT    NOT NULL,
    amount_cents        INTEGER NOT NULL,

    -- Every-N-days recurrence (recommended for weekly/bi-weekly)
    -- Pattern	            frequency_days	Notes
    -- Daily	            1	            Rare but valid
    -- Every other day	    2	
    -- Weekly	            7	
    -- Bi-weekly	        14	            ✅ paycheck standard
    -- Every 3 weeks	    21	
    -- Every 4 weeks	    28	
    -- Every 10 days	    10	            Some utilities
    -- Quarterly (approx)	91	            Not calendar-accurate
    -- Yearly (approx)	    365	            Leap years drift
    frequency_days      INTEGER NOT NULL DEFAULT 0,     -- e.g. 14 = bi-weekly; 0 = not used

    -- Monthly recurrence (1-31); NULL means "not monthly"
    day_of_month        INTEGER NULL,                   -- 1-31 or NULL

    -- Anchor + active window
    start_date          TEXT    NOT NULL,               -- 'YYYY-MM-DD' (anchor date)
    end_date            TEXT    NULL,                   -- 'YYYY-MM-DD' or NULL (still active)

    created_utc         TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    enabled             INTEGER NOT NULL DEFAULT 1,

    -- Optional future-proof fields (you can ignore these for now if you want)
    frequency           INTEGER NULL,                -- 'DAILY','WEEKLY','MONTHLY','YEARLY'
    interval            INTEGER NULL,                -- every N units (e.g. WEEKLY + interval 2)

    FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE,

    -- Basic sanity checks (SQLite CHECK is enforced)
    CHECK (enabled IN (0,1)),
    CHECK (amount_cents <> 0),
    CHECK (frequency_days >= 0),
    CHECK (day_of_month IS NULL OR (day_of_month BETWEEN 1 AND 31)),
    CHECK (
        frequency IS NULL
        OR frequency IN ('DAILY','WEEKLY','MONTHLY','YEARLY')
    ),
    CHECK (interval IS NULL OR interval >= 1)
);

-- Helpful indexes
CREATE INDEX IF NOT EXISTS ix_recurring_account_enabled
ON recurring(account_id, enabled);

CREATE INDEX IF NOT EXISTS ix_recurring_account_window
ON recurring(account_id, start_date, end_date);

-- OPTIONAL: prevent exact duplicates (same account/description/amount/anchor)
CREATE UNIQUE INDEX IF NOT EXISTS ux_recurring_dedup
ON recurring(account_id, description, amount_cents, start_date)
WHERE enabled = 1;

-- =========================
-- Recurring preferences: detected series the user excluded from the forecast, or forecasts at an amount they set.
-- (Also created lazily by RecurringPreferencesRepository for databases made before this table existed.)
-- =========================
CREATE TABLE IF NOT EXISTS [recurring_preferences] (
    account_id   INTEGER NOT NULL,
    series_key   TEXT    NOT NULL,
    included     INTEGER NOT NULL DEFAULT 1,
    amount_override_cents INTEGER NULL,  -- signed (charges negative); NULL = use the detected amount
    updated_utc  TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    PRIMARY KEY (account_id, series_key),
    FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE,
    CHECK (included IN (0,1))
);

-- =========================
-- Recurring (placeholder - expand later)
-- =========================
CREATE TABLE IF NOT EXISTS [reminders] (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    account_id          INTEGER NOT NULL,
    description 	    TEXT    NOT NULL,
    amount_cents        INTEGER NOT NULL,
    frequency_days      INTEGER NOT NULL,  -- e.g. 30 = monthly
    day_of_month        INTEGER NULL,      -- 1-31 or NULL
    start_date          TEXT    NOT NULL,  -- 'YYYY-MM-DD'
    end_date            TEXT    NULL,      -- 'YYYY-MM-DD' or NULL
    created_utc         TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
    enabled			    INTEGER NOT NULL DEFAULT 1,
    FOREIGN KEY (account_id) REFERENCES accounts(id) ON DELETE CASCADE
);

-- Top-level category groups (static/system)
CREATE TABLE IF NOT EXISTS category_groups (
    id              INTEGER PRIMARY KEY,
    code            TEXT    NOT NULL UNIQUE,     -- stable identifier (e.g. "INCOME", "HOUSING")
    name            TEXT    NOT NULL,            -- display name
    sort_order      INTEGER NOT NULL DEFAULT 0,
    is_system       INTEGER NOT NULL DEFAULT 1,  -- 1 = static group you ship
    is_active       INTEGER NOT NULL DEFAULT 1,
    created_utc     TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
);

CREATE INDEX IF NOT EXISTS ix_category_groups_active_sort
ON category_groups(is_active, sort_order, name);


-- Child categories (user can add/remove/rename)
CREATE TABLE IF NOT EXISTS categories (
    id                  INTEGER PRIMARY KEY,
    group_id             INTEGER NOT NULL,
    name                TEXT    NOT NULL,
    sort_order          INTEGER NOT NULL DEFAULT 0,
    is_active           INTEGER NOT NULL DEFAULT 1, -- soft delete
    created_utc         TEXT    NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),

    CONSTRAINT fk_categories_group
        FOREIGN KEY (group_id) REFERENCES category_groups(id)
        ON DELETE RESTRICT
);

-- Prevent duplicates inside the same group (case-insensitive)
CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_group_name_nocase
ON categories(group_id, name COLLATE NOCASE);

CREATE INDEX IF NOT EXISTS ix_categories_group_active_sort
ON categories(group_id, is_active, sort_order, name);


INSERT INTO category_groups (code, name, sort_order, is_system)
VALUES
  ('HOUSING',     'Housing',                 10, 1),
  ('TRANSPORT',   'Transportation',          20, 1),
  ('FOOD',        'Food',                    30, 1),
  ('UTILITIES',   'Utilities',               40, 1),
  ('HEALTH',      'Healthcare',              50, 1),
  ('DEBT',        'Debt Payments',           60, 1),
  ('SAVINGS',     'Savings & Investments',   70, 1),
  ('LIFESTYLE',   'Lifestyle',               80, 1)

ON CONFLICT(code) DO NOTHING;