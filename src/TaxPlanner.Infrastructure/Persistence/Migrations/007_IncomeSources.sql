-- Multi-income tables: consulting receipts/expenses/settings (Sec. 58 / 44ADA), capital gain lots, and other income entries.
CREATE TABLE IF NOT EXISTS consulting_receipts (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    client_name TEXT NOT NULL,
    invoice_date TEXT NOT NULL,
    received_date TEXT NULL,
    amount_before_gst TEXT NOT NULL DEFAULT '0',
    gst_amount TEXT NOT NULL DEFAULT '0',
    tds_deducted TEXT NOT NULL DEFAULT '0',
    receipt_mode TEXT NOT NULL DEFAULT 'BankTransfer',
    supply_type TEXT NOT NULL DEFAULT 'Domestic',
    note TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS consulting_expenses (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    category TEXT NOT NULL,
    expense_date TEXT NOT NULL,
    amount TEXT NOT NULL DEFAULT '0',
    is_depreciation INTEGER NOT NULL DEFAULT 0,
    note TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS consulting_settings (
    tax_year TEXT PRIMARY KEY,
    method TEXT NOT NULL DEFAULT 'PresumptiveSec58',
    declared_profit_override TEXT NULL,
    is_gst_registered INTEGER NOT NULL DEFAULT 0,
    is_qrmp_filer INTEGER NOT NULL DEFAULT 0,
    is_special_category_state INTEGER NOT NULL DEFAULT 0,
    has_opted_out_to_old_regime INTEGER NOT NULL DEFAULT 0,
    has_used_one_time_switch_back INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS capital_gain_lots (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    asset_category TEXT NOT NULL,
    security_name TEXT NOT NULL,
    buy_date TEXT NOT NULL,
    sell_date TEXT NULL,
    buy_cost TEXT NOT NULL DEFAULT '0',
    sale_value TEXT NOT NULL DEFAULT '0',
    fmv_2018 TEXT NULL,
    transfer_expenses TEXT NOT NULL DEFAULT '0',
    units TEXT NOT NULL DEFAULT '0',
    note TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS other_income_entries (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    type TEXT NOT NULL,
    entry_date TEXT NOT NULL,
    amount TEXT NOT NULL DEFAULT '0',
    tds_deducted TEXT NOT NULL DEFAULT '0',
    description TEXT NOT NULL DEFAULT ''
);

CREATE INDEX IF NOT EXISTS ix_consulting_receipts_tax_year ON consulting_receipts(tax_year);
CREATE INDEX IF NOT EXISTS ix_consulting_expenses_tax_year ON consulting_expenses(tax_year);
CREATE INDEX IF NOT EXISTS ix_capital_gain_lots_tax_year ON capital_gain_lots(tax_year);
CREATE INDEX IF NOT EXISTS ix_other_income_entries_tax_year ON other_income_entries(tax_year);
