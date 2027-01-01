using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Tax;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;
using TaxPlanner.Web.Infrastructure;
using TaxPlanner.Web.Services;
using TaxPlanner.Web.ViewModels;

namespace TaxPlanner.Web.Pages;

public sealed class TaxModel(
    ITaxYearContext taxYearContext,
    IQueryHandler<GetTaxCalculatorQuery, TaxCalculatorView> getCalculator,
    IQueryHandler<PreviewWhatIfQuery, TaxComparisonResult> previewWhatIf,
    IQueryHandler<GetBonusBreakdownQuery, BonusTaxBreakdown?> getBonusBreakdown,
    ICommandHandler<SaveTaxAssumptionsCommand, Result<TaxComparisonResult>> saveAssumptions) : PageModel
{
    [BindProperty(SupportsGet = true)] public long? ScenarioId { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Monthly rent cannot be negative.")]
    public decimal PreviewMonthlyRent { get; set; }

    [BindProperty, Required(ErrorMessage = "City is required."), StringLength(80)]
    public string PreviewCity { get; set; } = PlanningDefaults.City;

    [BindProperty] public DateOnly? PreviewSwitchRentFromDate { get; set; }
    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Post-switch rent cannot be negative.")]
    public decimal? PreviewSwitchMonthlyRent { get; set; }
    [BindProperty, StringLength(80)] public string? PreviewSwitchCity { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Sec. 123 amount cannot be negative.")]
    public decimal PreviewSec123 { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Sec. 124(3) amount cannot be negative.")]
    public decimal PreviewSec124OwnNps { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Sec. 126 self/family amount cannot be negative.")]
    public decimal PreviewSec126Self { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Sec. 126 parents amount cannot be negative.")]
    public decimal PreviewSec126Parents { get; set; }

    [BindProperty] public bool PreviewParentsSenior { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Sec. 133 donations amount cannot be negative.")]
    public decimal PreviewSec133 { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Home-loan interest cannot be negative.")]
    public decimal PreviewHomeLoan { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Bonus amount cannot be negative.")]
    public decimal PreviewBonusAmount { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Other taxable income cannot be negative.")]
    public decimal PreviewOtherIncome { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "TDS paid cannot be negative.")]
    public decimal PreviewTdsPaid { get; set; }

    [BindProperty] public bool IncludeSalary { get; set; } = true;
    [BindProperty] public bool IncludeConsulting { get; set; } = true;
    [BindProperty] public bool IncludeCapitalGains { get; set; } = true;
    [BindProperty] public bool IncludeOtherIncome { get; set; } = true;

    public List<(PersistedScenario Saved, HikeScenarioResult Result)> AvailableScenarios { get; private set; } = [];
    public PersistedScenario? SelectedScenario { get; private set; }
    public bool HasMultipleRentPeriods { get; private set; }
    public decimal SyncedSalaryTotal { get; private set; }
    public decimal SyncedConsultingProfit { get; private set; }
    public decimal SyncedConsultingTds { get; private set; }
    public decimal SyncedCapitalGainsTotal { get; private set; }
    public decimal SyncedOtherEntriesTotal { get; private set; }
    public decimal SyncedOtherEntriesTds { get; private set; }
    public bool HasConsultingData { get; private set; }
    public bool HasCapitalGainsData { get; private set; }
    public bool HasOtherEntriesData { get; private set; }
    public TaxComparisonResult Result { get; private set; } = null!;
    public BonusTaxBreakdown? BonusBreakdown { get; private set; }
    public TaxComparisonViewModel ComparisonView => new(Result, BonusBreakdown);

    private string _taxYear = string.Empty;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var view = await LoadAsync(cancellationToken);
        var ws = view.Workspace;
        var orderedRents = ws.RentPeriods.OrderBy(r => r.StartDate).ToList();
        var rent = orderedRents.FirstOrDefault();
        var secondRent = orderedRents.Count >= 2 ? orderedRents[1] : null;
        var nextEmployer = ws.SalaryPeriods.OrderBy(p => p.StartDate).Skip(1).FirstOrDefault();
        decimal Eligible(DeductionCategory category) => ws.Deductions.Where(d => d.Category == category).Sum(d => d.EligibleAmount);

        PreviewMonthlyRent = rent?.MonthlyRent ?? 0m;
        PreviewCity = rent?.City ?? PlanningDefaults.City;
        PreviewSwitchRentFromDate = secondRent?.StartDate ?? nextEmployer?.StartDate;
        PreviewSwitchMonthlyRent = secondRent?.MonthlyRent;
        PreviewSwitchCity = secondRent?.City ?? PreviewCity;
        PreviewSec123 = Eligible(DeductionCategory.Sec123);
        PreviewSec124OwnNps = Eligible(DeductionCategory.Sec124OwnNps);
        PreviewSec126Self = Eligible(DeductionCategory.Sec126SelfFamily);
        PreviewSec126Parents = Eligible(DeductionCategory.Sec126Parents);
        PreviewParentsSenior = ws.Deductions.Any(d => d.Category == DeductionCategory.Sec126Parents && d.IsSenior);
        PreviewSec133 = Eligible(DeductionCategory.Sec133);
        PreviewHomeLoan = Eligible(DeductionCategory.HomeLoanInterest);
        PreviewBonusAmount = SelectedScenario is not null && SelectedScenario.BonusAmount > 0m
            ? SelectedScenario.BonusAmount
            : ws.Settings.BonusAmount;
        PreviewOtherIncome = ws.Settings.OtherTaxableIncome;
        PreviewTdsPaid = ws.TaxPayments.Where(p => p.Type == TaxPaymentType.Tds).Sum(p => p.Amount);

        Result = SelectedScenario is not null ? await PreviewAsync(cancellationToken) : view.Baseline;
        BonusBreakdown = await LoadBonusBreakdownAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return Content($"<div class='banner banner-error'>{System.Net.WebUtility.HtmlEncode(ModelState.FirstErrorMessage())}</div>", "text/html");

        await LoadAsync(cancellationToken);
        var comparison = await EvaluateOrSaveAsync(cancellationToken);
        var bonusBreakdown = await LoadBonusBreakdownAsync(cancellationToken);
        return Partial("_TaxComparisonPartial", new TaxComparisonViewModel(comparison, bonusBreakdown));
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var view = await LoadAsync(cancellationToken);
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            Result = view.Baseline;
            return Page();
        }

        if (SelectedScenario is not null)
        {
            Result = await PreviewAsync(cancellationToken);
            BonusBreakdown = await LoadBonusBreakdownAsync(cancellationToken);
            ViewData["StatusMessage"] = $"Previewing tax plan for scenario '{SelectedScenario.Name}'. Baseline salary and saved deductions were not overwritten.";
            return Page();
        }

        await saveAssumptions.HandleAsync(new SaveTaxAssumptionsCommand(BuildRequest()), cancellationToken);
        TempData["StatusMessage"] = "Tax assumptions saved to local SQLite and recalculated across all pages.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSaveSnapshotAsync([FromServices] ICommandHandler<SaveSnapshotsCommand, Result> saveSnapshots, CancellationToken cancellationToken)
    {
        var view = await LoadAsync(cancellationToken);
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            Result = view.Baseline;
            return Page();
        }

        var comparison = await EvaluateOrSaveAsync(cancellationToken);
        await saveSnapshots.HandleAsync(new SaveSnapshotsCommand(_taxYear, comparison), cancellationToken);
        var label = SelectedScenario is not null ? $"scenario '{SelectedScenario.Name}'" : "baseline";
        TempData["StatusMessage"] = $"Saved immutable snapshots for {label}: New ({FormatInr.Currency(comparison.NewRegime.TotalTaxRounded)}) & Old ({FormatInr.Currency(comparison.OldRegime.TotalTaxRounded)}).";
        return RedirectToPage(new { scenarioId = SelectedScenario?.Id });
    }

    public async Task<IActionResult> OnGetExportCsvAsync([FromServices] IQueryHandler<ExportTaxComparisonCsvQuery, string> exportCsv, CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var csv = await exportCsv.HandleAsync(new ExportTaxComparisonCsvQuery(taxYear), cancellationToken);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"taxplanner-comparison-{taxYear}.csv");
    }

    private async Task<TaxCalculatorView> LoadAsync(CancellationToken cancellationToken)
    {
        _taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var view = await getCalculator.HandleAsync(new GetTaxCalculatorQuery(_taxYear), cancellationToken);
        AvailableScenarios = view.Scenarios;
        HasMultipleRentPeriods = view.Workspace.RentPeriods.Count > 1;
        SelectedScenario = ScenarioId is > 0
            ? AvailableScenarios.FirstOrDefault(s => s.Saved.Id == ScenarioId.Value).Saved
            : null;
        SyncedSalaryTotal = view.Baseline.SalarySummary.BaseSalaryGross + view.Baseline.NewRegime.BonusIncome;
        SyncedConsultingProfit = view.Baseline.ConsultingSummary?.TaxableProfitUsed ?? 0m;
        SyncedConsultingTds = view.Baseline.ConsultingSummary?.TotalTdsDeducted ?? 0m;
        SyncedCapitalGainsTotal = view.Baseline.NewRegime.SpecialRateStcgEquity
            + view.Baseline.NewRegime.SpecialRateOtherLtcg
            + view.Baseline.NewRegime.SpecialRateLtcgEquity
            + view.Baseline.NewRegime.SlabRateCapitalGains;
        var otherEntries = view.Workspace.OtherIncomeEntries ?? [];
        SyncedOtherEntriesTotal = otherEntries.Sum(e => e.Type == OtherIncomeType.HouseProperty
            ? TaxPlanner.Domain.Income.HousePropertyCalculator.Calculate(e.Amount, e.HouseProperty!).Income : e.Amount);
        SyncedOtherEntriesTds = otherEntries.Sum(e => e.TdsDeducted);
        HasConsultingData = view.Baseline.ActiveSources.HasConsulting;
        HasCapitalGainsData = view.Baseline.ActiveSources.HasCapitalGains;
        HasOtherEntriesData = otherEntries.Count > 0;
        return view;
    }

    private bool IsTemporaryScope => !IncludeSalary || !IncludeConsulting || !IncludeCapitalGains || !IncludeOtherIncome;

    /// <summary>Scenario selected or any source toggled off: preview only (never overwrites saved baseline).</summary>
    private async Task<TaxComparisonResult> EvaluateOrSaveAsync(CancellationToken cancellationToken) =>
        SelectedScenario is not null || IsTemporaryScope
            ? await PreviewAsync(cancellationToken)
            : (await saveAssumptions.HandleAsync(new SaveTaxAssumptionsCommand(BuildRequest()), cancellationToken)).Value;

    private Task<TaxComparisonResult> PreviewAsync(CancellationToken cancellationToken) =>
        previewWhatIf.HandleAsync(new PreviewWhatIfQuery(BuildRequest()), cancellationToken);

    private Task<BonusTaxBreakdown?> LoadBonusBreakdownAsync(CancellationToken cancellationToken) =>
        IncludeSalary && PreviewBonusAmount > 0m
            ? getBonusBreakdown.HandleAsync(new GetBonusBreakdownQuery(BuildRequest()), cancellationToken)
            : Task.FromResult<BonusTaxBreakdown?>(null);

    private WhatIfPreviewRequest BuildRequest() => new(
        _taxYear, PreviewMonthlyRent, PreviewCity, PreviewSec123, PreviewSec124OwnNps, PreviewSec126Self, PreviewSec126Parents,
        PreviewParentsSenior, PreviewSec133, PreviewHomeLoan, PreviewOtherIncome, PreviewTdsPaid,
        ScenarioId: SelectedScenario?.Id,
        BonusAmount: PreviewBonusAmount,
        IncludeSalary: IncludeSalary,
        IncludeConsulting: IncludeConsulting,
        IncludeCapitalGains: IncludeCapitalGains,
        IncludeOtherIncome: IncludeOtherIncome,
        SwitchRentFromDate: PreviewSwitchRentFromDate,
        SwitchMonthlyRent: PreviewSwitchMonthlyRent,
        SwitchCity: PreviewSwitchCity);
}
