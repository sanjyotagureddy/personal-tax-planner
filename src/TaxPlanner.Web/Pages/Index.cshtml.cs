using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Dashboard;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Web.Pages;

public sealed class IndexModel(ITaxYearContext taxYearContext) : PageModel
{
    public WorkspaceSnapshot Workspace { get; private set; } = null!;
    public TaxComparisonResult Result { get; private set; } = null!;
    public decimal DeclaredDeductionsTotal { get; private set; }
    public decimal BreakEvenRentMonthly { get; private set; }
    public bool HasBreakEven { get; private set; }
    public string PrimaryCity { get; private set; } = PlanningDefaults.City;

    public async Task OnGetAsync([FromServices] IQueryHandler<GetDashboardQuery, DashboardSummary> getDashboard, CancellationToken cancellationToken)
    {
        var taxYear = await taxYearContext.GetCurrentAsync(cancellationToken);
        var summary = await getDashboard.HandleAsync(new GetDashboardQuery(taxYear.ToString()), cancellationToken);
        Workspace = summary.Workspace;
        Result = summary.Comparison;
        DeclaredDeductionsTotal = summary.DeclaredDeductionsTotal;
        PrimaryCity = summary.PrimaryCity;
        HasBreakEven = summary.BreakEvenRentMonthly.HasValue;
        BreakEvenRentMonthly = summary.BreakEvenRentMonthly ?? 0m;
    }
}