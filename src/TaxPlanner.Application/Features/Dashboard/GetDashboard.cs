using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Dashboard;

public sealed record GetDashboardQuery(string TaxYear) : IQuery<DashboardSummary>;

public sealed class GetDashboardHandler(WorkspaceEvaluator evaluator) : IQueryHandler<GetDashboardQuery, DashboardSummary>
{
    public async Task<DashboardSummary> HandleAsync(GetDashboardQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (workspace, input, result) = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var primaryCity = workspace.RentPeriods.FirstOrDefault()?.City ?? PlanningDefaults.City;
        decimal? breakEven = result.SalarySummary.Basic > 0m
            ? TaxEngine.SolveBreakEvenMonthlyRent(input, primaryCity)?.BreakEvenMonthlyRent
            : null;

        return new DashboardSummary(workspace, result, workspace.Deductions.Sum(d => d.EligibleAmount), primaryCity, breakEven);
    }
}