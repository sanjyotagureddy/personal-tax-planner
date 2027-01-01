using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Hra;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Common;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class HraModel(ITaxYearContext taxYearContext, IQueryHandler<GetHraAnalysisQuery, HraAnalysisResult> getAnalysis) : PageModel
{
    [BindProperty] public long Id { get; set; }

    [BindProperty, Required(ErrorMessage = "Start date is required.")]
    public DateOnly StartDate { get; set; }

    [BindProperty, Required(ErrorMessage = "End date is required.")]
    public DateOnly EndDate { get; set; }

    [BindProperty, Required(ErrorMessage = "City is required."), StringLength(80)]
    public string City { get; set; } = PlanningDefaults.City;

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Monthly rent cannot be negative.")]
    public decimal MonthlyRent { get; set; }

    [BindProperty] public LandlordRelationship LandlordRelationship { get; set; } = LandlordRelationship.Unrelated;
    [BindProperty] public bool LandlordPanAvailable { get; set; }
    [BindProperty] public ProofStatus DocumentationStatus { get; set; } = ProofStatus.NotStarted;

    public string TaxYear { get; private set; } = string.Empty;
    public List<PersistedRentPeriod> RentPeriods { get; private set; } = [];
    public List<HraMonthBreakdown> Months { get; private set; } = [];
    public List<RentScenarioPoint> Scenarios { get; private set; } = [];
    public decimal TotalHraExemption { get; private set; }
    public decimal MaxAnnualExemption { get; private set; }
    public decimal ThresholdMonthlyRent { get; private set; }
    public decimal? BreakEvenMonthlyRent { get; private set; }
    public string AnalysisCity { get; private set; } = PlanningDefaults.City;
    public TaxRuleProfile Rule { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var year = Domain.Common.TaxYear.Parse(TaxYear);
        StartDate = year.StartDate;
        EndDate = year.EndDate;
    }

    public async Task<IActionResult> OnPostAddAsync([FromServices] ICommandHandler<AddRentPeriodCommand, Result> addRentPeriod, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            await LoadAsync(cancellationToken);
            return Page();
        }

        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await addRentPeriod.HandleAsync(new AddRentPeriodCommand(
            taxYear, StartDate, EndDate, City, MonthlyRent, LandlordRelationship, LandlordPanAvailable, DocumentationStatus, Id: Id), cancellationToken);
        if (result.IsFailure)
        {
            ViewData["ErrorMessage"] = result.Error!.Message;
            await LoadAsync(cancellationToken);
            return Page();
        }

        TempData["StatusMessage"] = Id > 0 ? "Rent period updated." : "Rent period added.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, [FromServices] ICommandHandler<DeleteRentPeriodCommand, Result> deleteRentPeriod, CancellationToken cancellationToken)
    {
        await deleteRentPeriod.HandleAsync(new DeleteRentPeriodCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Rent period removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportCsvAsync([FromServices] IQueryHandler<ExportHraCsvQuery, string> exportCsv, CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var csv = await exportCsv.HandleAsync(new ExportHraCsvQuery(taxYear), cancellationToken);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"taxplanner-hra-{taxYear}.csv");
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        TaxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var analysis = await getAnalysis.HandleAsync(new GetHraAnalysisQuery(TaxYear), cancellationToken);
        Rule = analysis.Rule;
        RentPeriods = analysis.RentPeriods;
        Months = analysis.Months;
        Scenarios = analysis.Scenarios;
        TotalHraExemption = analysis.TotalHraExemption;
        AnalysisCity = analysis.AnalysisCity;
        MaxAnnualExemption = analysis.MaxAnnualExemption;
        ThresholdMonthlyRent = analysis.ThresholdMonthlyRent;
        BreakEvenMonthlyRent = analysis.BreakEvenMonthlyRent;
    }
}
