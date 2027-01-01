-- Baseline schema (identical to the pre-migration Initialize script). Idempotent for existing databases.
CREATE TABLE IF NOT EXISTS tax_year_settings (
    tax_year TEXT PRIMARY KEY,
    regime_preference TEXT NOT NULL DEFAULT 'Auto',
    income_mode TEXT NOT NULL DEFAULT 'Salaried',
    is_government_employer INTEGER NOT NULL DEFAULT 0,
    other_taxable_income TEXT NOT NULL DEFAULT '0',
    employer_excess_accretion TEXT NOT NULL DEFAULT '0',
    auto_include_epf_sec123 INTEGER NOT NULL DEFAULT 0,
    other_payroll_deductions TEXT NOT NULL DEFAULT '0',
    active_rule_version_id TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS salary_periods (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    employer_name TEXT NOT NULL,
    start_date TEXT NOT NULL,
    end_date TEXT NULL,
    is_previous_employer INTEGER NOT NULL DEFAULT 0,
    pf_mode TEXT NOT NULL DEFAULT 'PercentOfBasic',
    pf_rate TEXT NOT NULL DEFAULT '0.12',
    gratuity_rate TEXT NOT NULL DEFAULT '0.0481',
    min_wage_ratio TEXT NOT NULL DEFAULT '0.50',
    professional_tax_annual TEXT NOT NULL DEFAULT '2500',
    basic TEXT NOT NULL DEFAULT '0',
    basket TEXT NOT NULL DEFAULT '0',
    hra TEXT NOT NULL DEFAULT '0',
    employer_pf TEXT NOT NULL DEFAULT '0',
    gratuity TEXT NOT NULL DEFAULT '0',
    employer_nps TEXT NOT NULL DEFAULT '0',
    employee_pf TEXT NOT NULL DEFAULT '0',
    other_cash TEXT NOT NULL DEFAULT '0',
    superannuation TEXT NOT NULL DEFAULT '0'
);

CREATE TABLE IF NOT EXISTS rent_periods (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    start_date TEXT NOT NULL,
    end_date TEXT NOT NULL,
    city TEXT NOT NULL,
    monthly_rent TEXT NOT NULL DEFAULT '0',
    landlord_relationship TEXT NOT NULL DEFAULT 'Unspecified',
    landlord_pan_available INTEGER NOT NULL DEFAULT 0,
    documentation_status TEXT NOT NULL DEFAULT 'NotStarted'
);

CREATE TABLE IF NOT EXISTS deductions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    category TEXT NOT NULL,
    amount_paid TEXT NOT NULL DEFAULT '0',
    eligible_amount TEXT NOT NULL DEFAULT '0',
    is_senior INTEGER NOT NULL DEFAULT 0,
    planning_status TEXT NOT NULL DEFAULT 'Planned',
    proof_status TEXT NOT NULL DEFAULT 'NotStarted',
    note TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS tax_payments (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    employer_period_id INTEGER NULL,
    type TEXT NOT NULL DEFAULT 'TDS',
    payment_date TEXT NOT NULL,
    amount TEXT NOT NULL DEFAULT '0',
    notes TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS snapshots (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    regime TEXT NOT NULL,
    rule_version_id TEXT NOT NULL,
    taxable_income_raw TEXT NOT NULL,
    taxable_income_rounded TEXT NOT NULL,
    total_tax_raw TEXT NOT NULL,
    total_tax_rounded TEXT NOT NULL,
    effective_rate TEXT NOT NULL,
    created_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS rule_versions (
    version_id TEXT PRIMARY KEY,
    tax_year TEXT NOT NULL,
    status TEXT NOT NULL,
    json_payload TEXT NOT NULL,
    loaded_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS scenarios (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    name TEXT NOT NULL,
    basis TEXT NOT NULL DEFAULT 'BaseSalary',
    hike_percent TEXT NULL,
    target_amount TEXT NULL,
    component_mode TEXT NOT NULL DEFAULT 'Proportional',
    lock_gratuity INTEGER NOT NULL DEFAULT 0,
    balancing_component TEXT NOT NULL DEFAULT 'Basket',
    effective_date TEXT NULL,
    bonus_label TEXT NOT NULL DEFAULT '',
    bonus_amount TEXT NOT NULL DEFAULT '0',
    employer_nps_rate_percent TEXT NOT NULL DEFAULT '0',
    created_at_utc TEXT NOT NULL,
    locked_basic TEXT NULL,
    locked_hra TEXT NULL,
    locked_employer_pf TEXT NULL
);

CREATE TABLE IF NOT EXISTS attachments (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tax_year TEXT NOT NULL,
    owner_type TEXT NOT NULL,
    owner_id INTEGER NOT NULL,
    original_file_name TEXT NOT NULL,
    stored_file_name TEXT NOT NULL,
    content_type TEXT NOT NULL,
    size_bytes INTEGER NOT NULL,
    sha256 TEXT NOT NULL,
    uploaded_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS recommendation_statuses (
    tax_year TEXT NOT NULL,
    rule_key TEXT NOT NULL,
    status TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL,
    PRIMARY KEY (tax_year, rule_key)
);
