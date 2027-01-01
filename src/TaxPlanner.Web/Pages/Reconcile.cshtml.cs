using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Reconcile;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Reconciliation;

namespace TaxPlanner.Web.Pages;

public sealed class ReconcileModel(ITaxYearContext taxYearContext, IQueryHandler<GetAppTotalsQuery, AppTotalsView> getTotals) : PageModel
{
    public string TaxYear { get; private set; } = string.Empty;
    public StatementTotals AppTotals { get; private set; } = null!;
    public StatementTotals StatementTotals { get; private set; } = new(0m, 0m, 0m, 0m, 0m, 0m);
    public ReconciliationReport? Report { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        TaxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        AppTotals = (await getTotals.HandleAsync(new GetAppTotalsQuery(TaxYear), cancellationToken)).AppTotals;
    }

    public async Task<IActionResult> OnPostCompareAsync(
        decimal salaryGross, decimal consultingReceipts, decimal dividends,
        decimal interest, decimal capitalGainsSaleValue, decimal tdsTotal,
        CancellationToken cancellationToken)
    {
        TaxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        AppTotals = (await getTotals.HandleAsync(new GetAppTotalsQuery(TaxYear), cancellationToken)).AppTotals;
        StatementTotals = new StatementTotals(salaryGross, consultingReceipts, dividends, interest, capitalGainsSaleValue, tdsTotal);
        Report = ReconciliationEngine.Compare(AppTotals, StatementTotals);
        return Page();
    }

    public async Task<IActionResult> OnGetExportCaPackAsync([FromServices] IQueryHandler<ExportCaPackQuery, string> exportPack, CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var csv = await exportPack.HandleAsync(new ExportCaPackQuery(taxYear), cancellationToken);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"taxplanner-ca-pack-{taxYear}.csv");
    }
}
