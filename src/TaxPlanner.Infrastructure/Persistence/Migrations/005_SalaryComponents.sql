-- Custom labeled salary line items per employer period (backward compatible with salary_periods totals).
CREATE TABLE IF NOT EXISTS salary_components (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    salary_period_id INTEGER NOT NULL,
    code TEXT NOT NULL,
    label TEXT NOT NULL,
    annual_amount TEXT NOT NULL DEFAULT '0',
    sort_order INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS ix_salary_components_period ON salary_components(salary_period_id);
