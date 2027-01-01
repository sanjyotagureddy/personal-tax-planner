using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;

namespace TaxPlanner.Application.Features.Shell;

/// <summary>Header badges shown on every page; derived from the actual income records present in the tax year.</summary>
public sealed record WorkspaceStatus(
    string TaxYear,
    IncomeSourcesSummary ActiveSources,
    string RuleVersion,
    RuleStatus RuleStatus,
    IReadOnlyList<string> AvailableTaxYears,
    string ProfileName = "Primary Profile",
    bool IsResident = true);

public sealed record GetWorkspaceStatusQuery(string TaxYear) : IQuery<WorkspaceStatus>;

public sealed class GetWorkspaceStatusHandler(WorkspaceEvaluator evaluator, IRuleCatalog ruleCatalog) : IQueryHandler<GetWorkspaceStatusQuery, WorkspaceStatus>
{
    public async Task<WorkspaceStatus> HandleAsync(GetWorkspaceStatusQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var workspace = await evaluator.LoadAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var rule = evaluator.ResolveRule(workspace);
        var years = ruleCatalog.LoadAll()
            .Select(r => r.TaxYear)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(y => y, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var activeSources = new IncomeSourcesSummary(
            HasSalary: workspace.SalaryPeriods.Count > 0,
            HasConsulting: (workspace.ConsultingReceipts?.Count ?? 0) > 0 || (workspace.ConsultingExpenses?.Count ?? 0) > 0,
            HasCapitalGains: workspace.CapitalGainLots?.Any(l => l.SellDate.HasValue) == true,
            HasOtherIncome: (workspace.OtherIncomeEntries?.Count ?? 0) > 0 || workspace.Settings.OtherTaxableIncome > 0m);

        var profile = workspace.Profile ?? new TaxpayerProfile();
        return new WorkspaceStatus(
            query.TaxYear,
            activeSources,
            rule.VersionId,
            rule.Status,
            years,
            profile.DisplayName,
            profile.IsResident);
    }
}
