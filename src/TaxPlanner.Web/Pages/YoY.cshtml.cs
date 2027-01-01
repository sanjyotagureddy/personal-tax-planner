using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Settings;
using TaxPlanner.Application.Features.YoY;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class YoYModel(
    ITaxYearContext taxYearContext,
    IQueryHandler<SimulateYoYQuery, List<YoYProjectionRow>> simulateYoY,
    IQueryHandler<GetSettingsQuery, SettingsView> getSettings) : PageModel
{
    [BindProperty, Range(1, 15, ErrorMessage = "Projection horizon must be between 1 and 15 years.")]
    public int Years { get; set; } = 5;

    [BindProperty, Range(-50, 200, ErrorMessage = "Annual hike % must be between -50% and 200%.")]
    public decimal AnnualHikePercent { get; set; } = 10m;

    [BindProperty] public HikeBasis Basis { get; set; } = HikeBasis.BaseSalary;

    [BindProperty, Range(0, 100, ErrorMessage = "Annual rent escalation must be between 0% and 100%.")]
    public decimal AnnualRentIncreasePercent { get; set; } = 5m;

    [BindProperty, Range(0, 14, ErrorMessage = "Employer NPS rate must be between 0% and 14%.")]
    public decimal EmployerNpsRatePercent { get; set; }

    public List<YoYProjectionRow> Rows { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) => Rows = await RunAsync(cancellationToken);

    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return Content($"<div class='banner banner-error'>{System.Net.WebUtility.HtmlEncode(ModelState.FirstErrorMessage())}</div>", "text/html");

        return Partial("_YoYResultPartial", await RunAsync(cancellationToken));
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            return Page();
        }

        Rows = await RunAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnGetExportCsvAsync(
        [FromServices] IQueryHandler<ExportYoYCsvQuery, string> exportCsv,
        CancellationToken cancellationToken,
        int years = 5, decimal annualHikePercent = 10m, HikeBasis basis = HikeBasis.BaseSalary,
        decimal annualRentIncreasePercent = 5m, decimal employerNpsRatePercent = 0m)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var csv = await exportCsv.HandleAsync(new ExportYoYCsvQuery(new SimulateYoYQuery(
            taxYear, years, annualHikePercent, basis, annualRentIncreasePercent, employerNpsRatePercent)), cancellationToken);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"taxplanner-yoy-projection-{taxYear}.csv");
    }

    private async Task<List<YoYProjectionRow>> RunAsync(CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        ViewData["BaselineBonus"] = (await getSettings.HandleAsync(new GetSettingsQuery(taxYear), cancellationToken)).Settings.BonusAmount;
        return await simulateYoY.HandleAsync(
            new SimulateYoYQuery(taxYear, Years, AnnualHikePercent, Basis, AnnualRentIncreasePercent, EmployerNpsRatePercent), cancellationToken);
    }
}
