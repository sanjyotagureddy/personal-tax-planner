using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Scenarios;
using TaxPlanner.Domain;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class ScenariosModel(ITaxYearContext taxYearContext, IQueryHandler<GetScenariosQuery, ScenariosView> getScenarios) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Scenario name is required."), StringLength(100)]
    public string Name { get; set; } = "10% Hike";

    [BindProperty] public HikeBasis Basis { get; set; } = HikeBasis.BaseSalary;

    [BindProperty, Range(-100, 1000, ErrorMessage = "Hike % must be between -100% and 1000%.")]
    public decimal? HikePercent { get; set; } = 10m;

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Target amount cannot be negative.")]
    public decimal? TargetAmount { get; set; }

    [BindProperty] public ComponentMode ComponentMode { get; set; } = ComponentMode.Proportional;
    [BindProperty] public bool LockGratuity { get; set; }
    [BindProperty] public SalaryComponentCode BalancingComponent { get; set; } = SalaryComponentCode.Basket;
    [BindProperty] public DateOnly? EffectiveDate { get; set; }

    [BindProperty, StringLength(80)]
    public string BonusLabel { get; set; } = string.Empty;

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Bonus amount cannot be negative.")]
    public decimal BonusAmount { get; set; }

    [BindProperty, Range(0, 14, ErrorMessage = "Employer NPS rate must be between 0% and 14%.")]
    public decimal EmployerNpsRatePercent { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Locked Basic cannot be negative.")]
    public decimal? LockedBasic { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Locked HRA cannot be negative.")]
    public decimal? LockedHra { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Locked Employer PF cannot be negative.")]
    public decimal? LockedEmployerPf { get; set; }

    public HikeScenarioResult? PreviewResult { get; private set; }
    public List<(PersistedScenario Saved, HikeScenarioResult Result)> SavedScenarios { get; private set; } = [];
    public SalarySummary? BaselineSummary { get; private set; }
    public TaxComparisonResult? BaselineTax { get; private set; }

    public Task OnGetAsync(CancellationToken cancellationToken) => LoadAsync(cancellationToken);

    public async Task<IActionResult> OnPostPreviewAsync([FromServices] IQueryHandler<PreviewScenarioQuery, HikeScenarioResult?> preview, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return Content($"<div class='banner banner-error'>{System.Net.WebUtility.HtmlEncode(ModelState.FirstErrorMessage())}</div>", "text/html");

        var result = await preview.HandleAsync(new PreviewScenarioQuery(await BuildDraftAsync(cancellationToken)), cancellationToken);
        return result is null
            ? Content("<div class='banner banner-info'>Add a salary profile on Salary &amp; Payroll first.</div>", "text/html")
            : Partial("_ScenarioPreviewPartial", result);
    }

    public async Task<IActionResult> OnPostSaveAsync([FromServices] ICommandHandler<SaveScenarioCommand, Result<long>> save, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            await LoadAsync(cancellationToken);
            return Page();
        }

        var draft = await BuildDraftAsync(cancellationToken);
        await save.HandleAsync(new SaveScenarioCommand(draft), cancellationToken);
        TempData["StatusMessage"] = $"Saved scenario '{draft.Name}'.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDuplicateAsync(long id, [FromServices] ICommandHandler<DuplicateScenarioCommand, Result<long>> duplicate, CancellationToken cancellationToken)
    {
        var result = await duplicate.HandleAsync(new DuplicateScenarioCommand(id), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Scenario duplicated." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRenameAsync(long id, string? newName, [FromServices] ICommandHandler<RenameScenarioCommand, Result> rename, CancellationToken cancellationToken)
    {
        var result = await rename.HandleAsync(new RenameScenarioCommand(id, newName), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Scenario renamed." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, [FromServices] ICommandHandler<DeleteScenarioCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteScenarioCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Scenario removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportCsvAsync([FromServices] IQueryHandler<ExportScenariosCsvQuery, string> exportCsv, CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var csv = await exportCsv.HandleAsync(new ExportScenariosCsvQuery(taxYear), cancellationToken);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"taxplanner-scenarios-{taxYear}.csv");
    }

    private async Task<PersistedScenario> BuildDraftAsync(CancellationToken cancellationToken)
    {
        var hasLocks = LockGratuity || EmployerNpsRatePercent > 0 || LockedBasic.HasValue || LockedHra.HasValue || LockedEmployerPf.HasValue;
        return new PersistedScenario(
            Id: 0,
            TaxYear: (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString(),
            Name: Name.Trim(),
            Basis: Basis,
            HikePercent: HikePercent,
            TargetAmount: TargetAmount,
            ComponentMode: hasLocks ? ComponentMode.Custom : ComponentMode,
            LockGratuity: LockGratuity,
            BalancingComponent: BalancingComponent,
            EffectiveDate: EffectiveDate,
            BonusLabel: BonusLabel ?? string.Empty,
            BonusAmount: BonusAmount,
            EmployerNpsRatePercent: EmployerNpsRatePercent,
            CreatedAtUtc: string.Empty,
            LockedBasic: LockedBasic,
            LockedHra: LockedHra,
            LockedEmployerPf: LockedEmployerPf);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var draft = await BuildDraftAsync(cancellationToken);
        var view = await getScenarios.HandleAsync(new GetScenariosQuery(draft.TaxYear, ModelState.IsValid ? draft : null), cancellationToken);
        BaselineTax = view.BaselineTax;
        BaselineSummary = view.BaselineTax.SalarySummary;
        PreviewResult = view.Preview;
        SavedScenarios = view.Saved;
    }
}
