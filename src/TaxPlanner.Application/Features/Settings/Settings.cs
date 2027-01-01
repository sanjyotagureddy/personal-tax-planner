using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Settings;

public sealed record SettingsView(
    TaxYearSettings Settings,
    TaxRuleProfile ActiveRule,
    List<PersistedSnapshot> Snapshots,
    string DatabasePath,
    IReadOnlyList<string> AvailableTaxYears);

public sealed record GetSettingsQuery(string TaxYear) : IQuery<SettingsView>;

public sealed class GetSettingsHandler(
    WorkspaceEvaluator evaluator,
    ISnapshotRepository snapshots,
    IDataStoreInfo dataStore,
    IRuleCatalog ruleCatalog) : IQueryHandler<GetSettingsQuery, SettingsView>
{
    public async Task<SettingsView> HandleAsync(GetSettingsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var settings = await evaluator.LoadSettingsAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var recent = await snapshots.ListRecentAsync(query.TaxYear, cancellationToken: cancellationToken).ConfigureAwait(false);
        var rule = evaluator.ResolveRule(new WorkspaceSnapshot(settings, [], [], [], [], []));
        var years = ruleCatalog.LoadAll()
            .Select(r => r.TaxYear)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(y => y, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new SettingsView(settings, rule, recent, dataStore.DatabasePath, years);
    }
}

public sealed record UpdateSettingsCommand(
    string TaxYear,
    bool IsGovernmentEmployer,
    bool AutoIncludeEmployeePfInSec123,
    decimal OtherTaxableIncome,
    decimal EmployerExcessAccretion,
    decimal OtherPayrollDeductionsAnnual,
    decimal? BonusAmount = null) : ICommand;

public sealed class UpdateSettingsHandler(WorkspaceEvaluator evaluator, ITaxYearSettingsRepository settings)
    : ICommandHandler<UpdateSettingsCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateSettingsCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var existing = await evaluator.LoadSettingsAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        await settings.SaveAsync(existing with
        {
            IsGovernmentEmployer = command.IsGovernmentEmployer,
            AutoIncludeEmployeePfInSec123 = command.AutoIncludeEmployeePfInSec123,
            OtherTaxableIncome = command.OtherTaxableIncome,
            EmployerExcessAccretion = command.EmployerExcessAccretion,
            OtherPayrollDeductionsAnnual = command.OtherPayrollDeductionsAnnual,
            BonusAmount = command.BonusAmount.HasValue ? Math.Max(0m, command.BonusAmount.Value) : existing.BonusAmount,
        }, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record SetActiveTaxYearCommand(string TaxYear) : ICommand;

public sealed class SetActiveTaxYearHandler(IAppSettingsRepository appSettings, IRuleCatalog ruleCatalog)
    : ICommandHandler<SetActiveTaxYearCommand, Result>
{
    public const string ActiveTaxYearSettingKey = "active_tax_year";

    public async Task<Result> HandleAsync(SetActiveTaxYearCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!TaxYear.TryParse(command.TaxYear, out var parsed))
            return Error.Validation("tax_year.invalid", $"'{command.TaxYear}' is not a valid tax year (expected YYYY-YY).");

        var hasRules = ruleCatalog.LoadAll().Any(r => string.Equals(r.TaxYear, parsed.ToString(), StringComparison.OrdinalIgnoreCase));
        if (!hasRules)
            return Error.Validation("tax_year.unsupported", $"No tax rules are available for TY {parsed}.");

        await appSettings.SetAsync(ActiveTaxYearSettingKey, parsed.ToString(), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record CreateTaxYearCommand(
    string NewTaxYear,
    string SourceTaxYear,
    bool SwitchToNewYear = true,
    bool CopyLatestSalaryFullYear = true,
    bool CopyDeductions = false) : ICommand<Result<string>>;

/// <summary>Clones an existing rule profile into a new Draft <c>rules/ty-YYYY-YY.json</c> file, registers it immediately, and optionally carries over the latest salary profile as a full Apr–Mar year.</summary>
public sealed class CreateTaxYearHandler(
    IRuleCatalog ruleCatalog,
    IRuleVersionRegistry ruleVersionRegistry,
    IAppSettingsRepository appSettings,
    ITaxYearSettingsRepository settingsRepo,
    ISalaryPeriodRepository salaryRepo,
    IDeductionRepository deductionRepo,
    WorkspaceEvaluator evaluator) : ICommandHandler<CreateTaxYearCommand, Result<string>>
{
    public async Task<Result<string>> HandleAsync(CreateTaxYearCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!TaxYear.TryParse(command.NewTaxYear, out var target))
            return Error.Validation("tax_year.invalid", $"'{command.NewTaxYear}' is not a valid tax year (expected YYYY-YY, e.g. 2027-28).");

        var targetLabel = target.ToString();
        var existingRules = ruleCatalog.LoadAll();
        if (existingRules.Any(r => string.Equals(r.TaxYear, targetLabel, StringComparison.OrdinalIgnoreCase)))
            return Error.Validation("tax_year.exists", $"TY {targetLabel} already exists.");

        var sourceRule = existingRules.FirstOrDefault(r => string.Equals(r.TaxYear, command.SourceTaxYear, StringComparison.OrdinalIgnoreCase))
            ?? existingRules.OrderByDescending(r => r.TaxYear, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (sourceRule is null)
            return Error.Validation("tax_year.no_source", "No existing rule profile found to clone.");

        var newProfile = sourceRule with
        {
            VersionId = $"TY-{targetLabel}-v1-draft",
            TaxYear = targetLabel,
            EffectiveFrom = target.StartDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            EffectiveTo = target.EndDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Status = RuleStatus.Draft,
            VerifiedOn = null,
            Notes = $"Cloned from {sourceRule.VersionId} for TY {targetLabel} planning. Verify slabs, caps & citations against official notifications before marking Verified.",
        };

        await ruleCatalog.SaveNewRuleAsync(newProfile, cancellationToken).ConfigureAwait(false);
        await ruleVersionRegistry.RegisterAsync([newProfile], cancellationToken).ConfigureAwait(false);

        var sourceSettings = await evaluator.LoadSettingsAsync(sourceRule.TaxYear, cancellationToken).ConfigureAwait(false);
        await settingsRepo.SaveAsync(TaxYearSettings.CreateDefault(targetLabel, newProfile.VersionId) with
        {
            IsGovernmentEmployer = sourceSettings.IsGovernmentEmployer,
            AutoIncludeEmployeePfInSec123 = sourceSettings.AutoIncludeEmployeePfInSec123,
        }, cancellationToken).ConfigureAwait(false);

        if (command.CopyLatestSalaryFullYear)
        {
            var sourcePeriods = await salaryRepo.ListAsync(sourceRule.TaxYear, cancellationToken).ConfigureAwait(false);
            var latest = sourcePeriods
                .Where(p => !p.IsPreviousEmployer)
                .OrderByDescending(p => p.StartDate)
                .FirstOrDefault()
                ?? sourcePeriods.OrderByDescending(p => p.StartDate).FirstOrDefault();

            if (latest is not null)
            {
                await salaryRepo.SaveAsync(latest with
                {
                    Id = 0,
                    TaxYear = targetLabel,
                    StartDate = target.StartDate,
                    EndDate = target.EndDate,
                    IsPreviousEmployer = false,
                }, cancellationToken).ConfigureAwait(false);
            }
        }

        if (command.CopyDeductions)
        {
            var sourceDeductions = await deductionRepo.ListAsync(sourceRule.TaxYear, cancellationToken).ConfigureAwait(false);
            foreach (var d in sourceDeductions)
            {
                await deductionRepo.SaveAsync(d with
                {
                    Id = 0,
                    TaxYear = targetLabel,
                    PlanningStatus = PlanningStatus.Planned,
                    ProofStatus = ProofStatus.NotStarted,
                }, cancellationToken).ConfigureAwait(false);
            }
        }

        if (command.SwitchToNewYear)
            await appSettings.SetAsync(SetActiveTaxYearHandler.ActiveTaxYearSettingKey, targetLabel, cancellationToken).ConfigureAwait(false);

        return targetLabel;
    }
}
