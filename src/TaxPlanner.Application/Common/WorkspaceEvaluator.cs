using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Common;

public sealed record EvaluatedWorkspace(WorkspaceSnapshot Workspace, TaxCalculationInput Input, TaxComparisonResult Result);

/// <summary>Loads the persistent Taxpayer Profile + persisted state of a tax year and runs the central tax engine over it.</summary>
public sealed class WorkspaceEvaluator(
    ITaxYearSettingsRepository settings,
    ISalaryPeriodRepository salaryPeriods,
    IRentPeriodRepository rentPeriods,
    IDeductionRepository deductions,
    ITaxPaymentRepository taxPayments,
    ISnapshotRepository snapshots,
    IConsultingReceiptRepository consultingReceipts,
    IConsultingExpenseRepository consultingExpenses,
    IConsultingSettingsRepository consultingSettings,
    ICapitalGainLotRepository capitalGainLots,
    IOtherIncomeRepository otherIncome,
    IRuleCatalog ruleCatalog,
    ITaxpayerProfileRepository? profileRepository = null)
{
    public async Task<TaxYearSettings> LoadSettingsAsync(string taxYear, CancellationToken cancellationToken = default) =>
        await settings.FindAsync(taxYear, cancellationToken).ConfigureAwait(false)
            ?? TaxYearSettings.CreateDefault(taxYear, ruleCatalog.DefaultVersionIdFor(taxYear));

    public async Task<WorkspaceSnapshot> LoadAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var profile = profileRepository is null
            ? new TaxpayerProfile()
            : await profileRepository.GetAsync(cancellationToken).ConfigureAwait(false);
        return new(
            await LoadSettingsAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await salaryPeriods.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await rentPeriods.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await deductions.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await taxPayments.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await snapshots.ListRecentAsync(taxYear, cancellationToken: cancellationToken).ConfigureAwait(false),
            await consultingReceipts.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await consultingExpenses.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await consultingSettings.GetAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await capitalGainLots.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            await otherIncome.ListAsync(taxYear, cancellationToken).ConfigureAwait(false),
            profile);
    }

    public TaxRuleProfile ResolveRule(WorkspaceSnapshot workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return ruleCatalog.GetActiveRule(workspace.Settings.TaxYear, workspace.Settings.ActiveRuleVersionId);
    }

    public async Task<EvaluatedWorkspace> EvaluateAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var workspace = await LoadAsync(taxYear, cancellationToken).ConfigureAwait(false);
        var input = BuildInput(workspace, ResolveRule(workspace));
        return new EvaluatedWorkspace(workspace, input, TaxEngine.Compare(input));
    }

    public static TaxCalculationInput BuildInput(WorkspaceSnapshot workspace, TaxRuleProfile rule)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var s = workspace.Settings;
        var p = workspace.Profile ?? new TaxpayerProfile();
        var rawCs = workspace.ConsultingSettings ?? new ConsultingSettings();
        // Merge cross-year Profile attributes onto ConsultingSettings so GST & Form 10-IEA state carry across years.
        var effectiveCs = rawCs with
        {
            IsGstRegistered = rawCs.IsGstRegistered || p.IsGstRegistered,
            IsQrmpFiler = rawCs.IsQrmpFiler || p.IsQrmpFiler,
            IsSpecialCategoryState = rawCs.IsSpecialCategoryState || p.IsSpecialCategoryState,
            HasOptedOutToOldRegime = rawCs.HasOptedOutToOldRegime || p.HasOptedOutToOldRegime,
            HasUsedOneTimeSwitchBack = rawCs.HasUsedOneTimeSwitchBack || p.HasUsedOneTimeSwitchBack,
        };

        var taxYear = TaxYear.Parse(s.TaxYear);
        List<BonusItem>? bonuses = s.BonusAmount > 0m
            ? [new BonusItem(PlanningDefaults.BonusLabel, s.BonusAmount, taxYear.EndDate)]
            : null;
        return new TaxCalculationInput(
            TaxYear: s.TaxYear,
            IsGovernmentEmployer: s.IsGovernmentEmployer || p.IsGovernmentEmployer,
            SalaryPeriods: [.. workspace.SalaryPeriods.Select(sp => sp.ToEngineModel())],
            RentPeriods: [.. workspace.RentPeriods.Select(r => r.ToEngineModel())],
            Deductions: [.. workspace.Deductions.Select(d => d.ToEngineModel())],
            OtherTaxableIncome: s.OtherTaxableIncome,
            TdsPaid: workspace.TaxPayments.Where(tp => tp.Type == TaxPaymentType.Tds).Sum(tp => tp.Amount),
            EmployerExcessAccretion: s.EmployerExcessAccretion,
            RuleProfile: rule,
            BonusItems: bonuses,
            AutoIncludeEmployeePfInSec123: s.AutoIncludeEmployeePfInSec123,
            OtherPayrollDeductionsAnnual: s.OtherPayrollDeductionsAnnual,
            ConsultingReceipts: workspace.ConsultingReceipts is { Count: > 0 } cr ? [.. cr.Select(r => r.ToEngineModel())] : null,
            ConsultingExpenses: workspace.ConsultingExpenses is { Count: > 0 } ce ? [.. ce.Select(e => e.ToEngineModel())] : null,
            ConsultingSettings: effectiveCs,
            CapitalGainLots: workspace.CapitalGainLots is { Count: > 0 } cg ? [.. cg.Select(l => l.ToEngineModel())] : null,
            OtherIncomeEntries: workspace.OtherIncomeEntries is { Count: > 0 } oi ? [.. oi.Select(o => o.ToEngineModel())] : null,
            IsResident: p.IsResident,
            AgeBracket: p.AgeBracket);
    }
}
