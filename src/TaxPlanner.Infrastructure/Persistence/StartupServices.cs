using System.Text.Json;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>Records every loaded rule profile (immutable once stored) for auditability.</summary>
internal sealed class RuleVersionRegistrar(DbSession db, TimeProvider clock) : IRuleVersionRegistry
{
    public async Task RegisterAsync(IEnumerable<TaxRuleProfile> profiles, CancellationToken cancellationToken = default)
    {
        foreach (var profile in profiles)
        {
            await db.ExecuteAsync(
                """
                INSERT INTO rule_versions (version_id, tax_year, status, json_payload, loaded_at_utc)
                VALUES (@VersionId, @TaxYear, @Status, @Json, @Now)
                ON CONFLICT(version_id) DO NOTHING;
                """,
                new
                {
                    profile.VersionId,
                    profile.TaxYear,
                    Status = profile.Status.ToString(),
                    Json = JsonSerializer.Serialize(profile, StorageJson.Options),
                    Now = StorageFormat.Timestamp(clock),
                }, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>Imports the optional, gitignored <c>seed.local.json</c> once, when the tax year has no salary data yet.</summary>
internal sealed class LocalSeedImporter(
    IUnitOfWork unitOfWork,
    ITaxYearSettingsRepository settings,
    ISalaryPeriodRepository salaryPeriods,
    IRentPeriodRepository rentPeriods,
    IDeductionRepository deductions)
{
    public async Task<bool> ImportIfEmptyAsync(string seedFilePath, string defaultTaxYear, string defaultRuleVersionId, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(seedFilePath))
            return false;

        var seed = JsonSerializer.Deserialize<LocalSeedFile>(await File.ReadAllTextAsync(seedFilePath, cancellationToken).ConfigureAwait(false), StorageJson.Options);
        if (seed?.SalaryProfile is not { } sp)
            return false;

        var taxYear = seed.TaxProfile?.TaxYear ?? defaultTaxYear;
        var range = TaxYear.Parse(taxYear);
        if ((await salaryPeriods.ListAsync(taxYear, cancellationToken).ConfigureAwait(false)).Count > 0)
            return false;

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await settings.SaveAsync(TaxYearSettings.CreateDefault(taxYear, defaultRuleVersionId) with
            {
                RegimePreference = StorageCodes.Parse(seed.TaxProfile?.RegimePreference, RegimePreference.Auto),
            }, ct).ConfigureAwait(false);

            await salaryPeriods.SaveAsync(new PersistedSalaryPeriod(
                Id: 0,
                TaxYear: taxYear,
                EmployerName: sp.EmployerName ?? PlanningDefaults.EmployerName,
                StartDate: DateOnly.TryParse(sp.EffectiveDate, System.Globalization.CultureInfo.InvariantCulture, out var start) ? start : range.StartDate,
                EndDate: range.EndDate,
                IsPreviousEmployer: false,
                PfMode: Enum.TryParse<PfCalculationMode>(sp.DerivationRules?.EmployerPfMode, true, out var pfMode) ? pfMode : PfCalculationMode.PercentOfBasic,
                PfRate: sp.DerivationRules?.EmployerPfRate ?? PlanningDefaults.EmployerPfRate,
                GratuityRate: sp.DerivationRules?.GratuityRateOfWages ?? PlanningDefaults.GratuityRate,
                MinWageRatio: sp.DerivationRules?.MinWageShareOfRemuneration ?? PlanningDefaults.MinWageRatio,
                ProfessionalTaxAnnual: sp.ProfessionalTaxAnnual,
                Basic: sp.Basic,
                Basket: sp.BasketAllowances,
                Hra: sp.Hra,
                EmployerPf: sp.EmployerPF,
                Gratuity: sp.Gratuity,
                EmployerNps: sp.EmployerNPS,
                EmployeePf: sp.EmployeePF,
                OtherCash: 0m,
                Superannuation: 0m), ct).ConfigureAwait(false);

            if (seed.RentProfile is { } rent)
            {
                await rentPeriods.SaveAsync(new PersistedRentPeriod(
                    0, taxYear,
                    DateOnly.TryParse(rent.StartDate, System.Globalization.CultureInfo.InvariantCulture, out var rs) ? rs : range.StartDate,
                    DateOnly.TryParse(rent.EndDate, System.Globalization.CultureInfo.InvariantCulture, out var re) ? re : range.EndDate,
                    rent.City ?? PlanningDefaults.City,
                    rent.MonthlyRent,
                    StorageCodes.Parse(rent.LandlordRelationship, LandlordRelationship.Unspecified),
                    LandlordPanAvailable: false,
                    StorageCodes.Parse(rent.DocumentationStatus, ProofStatus.NotStarted)), ct).ConfigureAwait(false);
            }

            foreach (var d in seed.Deductions ?? [])
            {
                await deductions.SaveAsync(new PersistedDeduction(
                    0, taxYear,
                    Enum.TryParse<DeductionCategory>(d.Category, true, out var category) ? category : DeductionCategory.Other,
                    d.PlannedEligibleAmount, d.PlannedEligibleAmount, IsSenior: false,
                    PlanningStatus.Planned, ProofStatus.NotStarted, d.Note ?? string.Empty), ct).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}