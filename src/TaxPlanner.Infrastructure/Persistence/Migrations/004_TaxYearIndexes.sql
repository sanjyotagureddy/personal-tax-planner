-- Every feature query filters by tax year.
CREATE INDEX IF NOT EXISTS ix_salary_periods_tax_year ON salary_periods (tax_year, start_date);
CREATE INDEX IF NOT EXISTS ix_rent_periods_tax_year ON rent_periods (tax_year, start_date);
CREATE INDEX IF NOT EXISTS ix_deductions_tax_year ON deductions (tax_year, category);
CREATE INDEX IF NOT EXISTS ix_tax_payments_tax_year ON tax_payments (tax_year, payment_date);
CREATE INDEX IF NOT EXISTS ix_scenarios_tax_year ON scenarios (tax_year);
CREATE INDEX IF NOT EXISTS ix_attachments_tax_year ON attachments (tax_year);
CREATE INDEX IF NOT EXISTS ix_snapshots_tax_year ON snapshots (tax_year, id);