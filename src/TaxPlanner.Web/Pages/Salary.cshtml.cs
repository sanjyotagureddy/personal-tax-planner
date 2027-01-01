using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Salary;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class SalaryRowInput
{
    public SalaryComponentCode Code { get; set; }

    [Required(ErrorMessage = "Component label is required."), StringLength(80)]
    public string Label { get; set; } = string.Empty;

    [Range(0, double.MaxValue, ErrorMessage = "Component amount cannot be negative.")]
    public decimal AnnualAmount { get; set; }
}

public sealed class SalaryModel(ITaxYearContext taxYearContext, IQueryHandler<GetSalaryProfileQuery, SalaryProfileView> getProfile) : PageModel
{
    [BindProperty(SupportsGet = true)] public long PeriodId { get; set; }

    [BindProperty(SupportsGet = true)] public bool NewPeriod { get; set; }

    [BindProperty, Required(ErrorMessage = "Employer name is required."), StringLength(120)]
    public string EmployerName { get; set; } = PlanningDefaults.EmployerName;

    [BindProperty] public DateOnly StartDate { get; set; }
    [BindProperty] public DateOnly? EndDate { get; set; }
    [BindProperty] public bool IsPreviousEmployer { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Professional tax cannot be negative.")]
    public decimal ProfessionalTaxAnnual { get; set; } = PlanningDefaults.ProfessionalTaxAnnual;

    [BindProperty] public PfCalculationMode PfMode { get; set; } = PfCalculationMode.PercentOfBasic;

    [BindProperty, Range(0, 100, ErrorMessage = "PF rate must be between 0% and 100%.")]
    public decimal PfRatePercent { get; set; } = PlanningDefaults.EmployerPfRate * 100m;

    [BindProperty, Range(0, 100, ErrorMessage = "Gratuity rate must be between 0% and 100%.")]
    public decimal GratuityRatePercent { get; set; } = PlanningDefaults.GratuityRate * 100m;

    [BindProperty, Range(0, 100, ErrorMessage = "Minimum wage threshold must be between 0% and 100%.")]
    public decimal MinWagePercent { get; set; } = PlanningDefaults.MinWageRatio * 100m;

    [BindProperty] public List<SalaryRowInput> Components { get; set; } = [];

    public string TaxYear { get; private set; } = string.Empty;
    public SalarySummary Summary { get; private set; } = null!;
    public TaxRuleProfile Rule { get; private set; } = null!;
    public List<PersistedSalaryPeriod> AllPeriods { get; private set; } = [];

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadAsync(cancellationToken);

    public async Task<IActionResult> OnPostAsync(
        string? action,
        [FromServices] ICommandHandler<SaveSalaryLedgerCommand, Result<SalarySummary>> saveLedger,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            await LoadSummaryOnlyAsync(cancellationToken);
            return Page();
        }

        var autoDerive = string.Equals(action, "derive", StringComparison.OrdinalIgnoreCase);
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var mapped = Components
            .Where(c => !string.IsNullOrWhiteSpace(c.Label))
            .Select(c => new SalaryComponentInput(c.Code, c.Label.Trim(), c.AnnualAmount))
            .ToList();

        var result = await saveLedger.HandleAsync(new SaveSalaryLedgerCommand(
            taxYear, PeriodId, EmployerName, ProfessionalTaxAnnual,
            PfMode, PfRatePercent, GratuityRatePercent, MinWagePercent,
            autoDerive, mapped, StartDate, EndDate, IsPreviousEmployer), cancellationToken);

        if (result.IsFailure)
        {
            ViewData["ErrorMessage"] = result.Error!.Message;
            await LoadSummaryOnlyAsync(cancellationToken);
            return Page();
        }

        TempData["StatusMessage"] = autoDerive
            ? $"Derived PF & Gratuity and saved '{EmployerName.Trim()}'."
            : $"Saved '{EmployerName.Trim()}'. All tax, HRA, Yearly Income, scenario, and YoY pages are updated.";
        return PeriodId > 0 ? RedirectToPage(new { periodId = PeriodId }) : RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeletePeriodAsync(
        long id,
        [FromServices] ICommandHandler<Application.Features.Planner.DeleteSalaryPeriodCommand, Result> deletePeriod,
        CancellationToken cancellationToken)
    {
        await deletePeriod.HandleAsync(new Application.Features.Planner.DeleteSalaryPeriodCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Employer period removed.";
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        TaxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var ty = Domain.Common.TaxYear.Parse(TaxYear);
        var view = await getProfile.HandleAsync(new GetSalaryProfileQuery(TaxYear, NewPeriod ? null : (PeriodId > 0 ? PeriodId : null)), cancellationToken);
        Rule = view.Rule;
        Summary = view.Summary;
        AllPeriods = view.AllPeriods ?? [];

        if (NewPeriod)
        {
            PeriodId = 0;
            EmployerName = "New Employer";
            StartDate = ty.StartDate;
            EndDate = ty.EndDate;
            IsPreviousEmployer = false;
            ProfessionalTaxAnnual = PlanningDefaults.ProfessionalTaxAnnual;
            Components = [.. GetSalaryProfileHandler.BuildDefaultComponents(null).Select(c => new SalaryRowInput
            {
                Code = c.Code,
                Label = c.Label,
                AnnualAmount = c.AnnualAmount,
            })];
            return;
        }

        if (view.CurrentPeriod is { } p)
        {
            PeriodId = p.Id;
            EmployerName = p.EmployerName;
            StartDate = p.StartDate;
            EndDate = p.EndDate;
            IsPreviousEmployer = p.IsPreviousEmployer;
            ProfessionalTaxAnnual = p.ProfessionalTaxAnnual;
            PfMode = p.PfMode;
            PfRatePercent = p.PfRate * 100m;
            GratuityRatePercent = p.GratuityRate * 100m;
            MinWagePercent = p.MinWageRatio * 100m;
        }
        else
        {
            StartDate = ty.StartDate;
            EndDate = ty.EndDate;
        }

        Components = [.. view.Components.Select(c => new SalaryRowInput
        {
            Code = c.Code,
            Label = c.Label,
            AnnualAmount = c.AnnualAmount,
        })];
    }

    private async Task LoadSummaryOnlyAsync(CancellationToken cancellationToken)
    {
        TaxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var view = await getProfile.HandleAsync(new GetSalaryProfileQuery(TaxYear, PeriodId > 0 ? PeriodId : null), cancellationToken);
        Rule = view.Rule;
        Summary = view.Summary;
        AllPeriods = view.AllPeriods ?? [];
    }
}
