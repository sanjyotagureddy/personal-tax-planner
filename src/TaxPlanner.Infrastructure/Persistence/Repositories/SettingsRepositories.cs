using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class TaxYearSettingsRepository(DbSession db) : ITaxYearSettingsRepository
{
    public async Task<TaxYearSettings?> FindAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            """
            SELECT tax_year, regime_preference, is_government_employer, other_taxable_income,
                   employer_excess_accretion, auto_include_epf_sec123, other_payroll_deductions, active_rule_version_id,
                   bonus_amount
            FROM tax_year_settings WHERE tax_year = @taxYear
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return row is null ? null : new TaxYearSettings(
            row.TaxYear,
            StorageCodes.Parse(row.RegimePreference, RegimePreference.Auto),
            row.IsGovernmentEmployer != 0,
            StorageFormat.ParseDecimal(row.OtherTaxableIncome),
            StorageFormat.ParseDecimal(row.EmployerExcessAccretion),
            row.AutoIncludeEpfSec123 != 0,
            StorageFormat.ParseDecimal(row.OtherPayrollDeductions),
            row.ActiveRuleVersionId,
            StorageFormat.ParseDecimal(row.BonusAmount));
    }

    public Task SaveAsync(TaxYearSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return db.ExecuteAsync(
            """
            INSERT INTO tax_year_settings (
                tax_year, regime_preference, is_government_employer, other_taxable_income,
                employer_excess_accretion, auto_include_epf_sec123, other_payroll_deductions, active_rule_version_id,
                bonus_amount)
            VALUES (@TaxYear, @RegimePreference, @IsGovernmentEmployer, @OtherTaxableIncome,
                    @EmployerExcessAccretion, @AutoIncludeEpfSec123, @OtherPayrollDeductions, @ActiveRuleVersionId,
                    @BonusAmount)
            ON CONFLICT(tax_year) DO UPDATE SET
                regime_preference = excluded.regime_preference,
                is_government_employer = excluded.is_government_employer,
                other_taxable_income = excluded.other_taxable_income,
                employer_excess_accretion = excluded.employer_excess_accretion,
                auto_include_epf_sec123 = excluded.auto_include_epf_sec123,
                other_payroll_deductions = excluded.other_payroll_deductions,
                active_rule_version_id = excluded.active_rule_version_id,
                bonus_amount = excluded.bonus_amount;
            """,
            new
            {
                settings.TaxYear,
                RegimePreference = StorageCodes.ToCode(settings.RegimePreference),
                IsGovernmentEmployer = settings.IsGovernmentEmployer ? 1 : 0,
                OtherTaxableIncome = StorageFormat.Format(settings.OtherTaxableIncome),
                EmployerExcessAccretion = StorageFormat.Format(settings.EmployerExcessAccretion),
                AutoIncludeEpfSec123 = settings.AutoIncludeEmployeePfInSec123 ? 1 : 0,
                OtherPayrollDeductions = StorageFormat.Format(settings.OtherPayrollDeductionsAnnual),
                settings.ActiveRuleVersionId,
                BonusAmount = StorageFormat.Format(settings.BonusAmount),
            },
            cancellationToken);
    }

    private sealed class Row
    {
        public string TaxYear { get; set; } = "";
        public string RegimePreference { get; set; } = "";
        public long IsGovernmentEmployer { get; set; }
        public string OtherTaxableIncome { get; set; } = "0";
        public string EmployerExcessAccretion { get; set; } = "0";
        public long AutoIncludeEpfSec123 { get; set; }
        public string OtherPayrollDeductions { get; set; } = "0";
        public string ActiveRuleVersionId { get; set; } = "";
        public string BonusAmount { get; set; } = "0";
    }
}

internal sealed class AppSettingsRepository(DbSession db, TimeProvider clock) : IAppSettingsRepository
{
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        db.QuerySingleOrDefaultAsync<string>("SELECT value FROM app_settings WHERE key = @key", new { key }, cancellationToken);

    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO app_settings (key, value, updated_at_utc) VALUES (@key, @value, @now)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at_utc = excluded.updated_at_utc;
            """,
            new { key, value, now = StorageFormat.Timestamp(clock) },
            cancellationToken);
}