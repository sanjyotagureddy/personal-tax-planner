using TaxPlanner.Application;
using TaxPlanner.Application.Features.Dashboard;
using TaxPlanner.Application.Features.Hra;
using TaxPlanner.Application.Features.Planner;
using TaxPlanner.Application.Features.Salary;
using TaxPlanner.Application.Features.Scenarios;
using TaxPlanner.Application.Features.Tax;
using TaxPlanner.Application.Features.YoY;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Tests.Characterization;

/// <summary>
/// Golden-master tests that pin every use-case output for one synthetic, deterministic workspace.
/// The snapshots were approved against the original TaxPlanningService; the vertical slices must reproduce them exactly.
/// </summary>
public sealed class UseCaseCharacterizationTests : IAsyncLifetime
{
    private const string TaxYear = "2026-27";

    private TestHost _host = null!;
    private long _hikeScenarioId;
    private long _offerScenarioId;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));

        await _host.SendAsync(new SaveSalaryProfileCommand(
            TaxYear, 0, "Synthetic Corp",
            Basic: 2_000_000m, Basket: 1_027_196m, Hra: 2_787_196m,
            EmployerPf: 240_000m, Gratuity: 145_608m, EmployerNps: 0m, EmployeePf: 240_000m,
            OtherCash: 0m, Superannuation: 0m, ProfessionalTaxAnnual: 2_500m,
            PfMode: PfCalculationMode.PercentOfBasic, PfRatePercent: 12m, GratuityRatePercent: 4.81m, MinWagePercent: 50m,
            AutoDeriveStatutoryComponents: false));

        await _host.SendAsync(new AddRentPeriodCommand(
            TaxYear, new DateOnly(2026, 4, 1), new DateOnly(2026, 9, 30), "Pune", 50_000m, LandlordRelationship.Unrelated, true, ProofStatus.Verified));
        await _host.SendAsync(new AddRentPeriodCommand(
            TaxYear, new DateOnly(2026, 10, 1), new DateOnly(2027, 3, 31), "Bengaluru", 65_000m, LandlordRelationship.Unrelated, false, ProofStatus.NotStarted));

        foreach (var (category, amount, senior) in new[]
        {
            (DeductionCategory.Sec123, 150_000m, false),
            (DeductionCategory.Sec124OwnNps, 50_000m, false),
            (DeductionCategory.Sec126SelfFamily, 25_000m, false),
            (DeductionCategory.Sec126Parents, 50_000m, true),
            (DeductionCategory.HomeLoanInterest, 200_000m, false),
        })
        {
            await _host.SendAsync(new AddDeductionCommand(TaxYear, category, amount, amount, senior, PlanningStatus.Planned, ProofStatus.NotStarted, "char"));
        }

        await _host.SendAsync(new AddTaxPaymentCommand(TaxYear, TaxPaymentType.Tds, new DateOnly(2026, 7, 31), 100_000m, "Jul TDS"));
        await _host.SendAsync(new AddTaxPaymentCommand(TaxYear, TaxPaymentType.AdvanceTax, new DateOnly(2026, 9, 10), 50_000m, "Q2"));

        _hikeScenarioId = (await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, TaxYear, "10% Appraisal", HikeBasis.BaseSalary, 10m, null,
            ComponentMode.Proportional, false, SalaryComponentCode.Basket, null, "", 0m, 0m, "2026-01-01T00:00:00Z")))).Value;
        _offerScenarioId = (await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, TaxYear, "Offer 7.5M + NPS", HikeBasis.Ctc, null, 7_500_000m,
            ComponentMode.Proportional, true, SalaryComponentCode.Basket, new DateOnly(2026, 10, 1), "Joining bonus", 200_000m, 10m,
            "2026-01-01T00:00:00Z")))).Value;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task CurrentTaxComparison_IsUnchanged() =>
        SnapshotAssert.MatchesJson("tax-comparison", (await _host.QueryAsync(new GetTaxCalculatorQuery(TaxYear))).Baseline);

    [Fact]
    public async Task Dashboard_IsUnchanged()
    {
        var d = await _host.QueryAsync(new GetDashboardQuery(TaxYear));
        SnapshotAssert.MatchesJson("dashboard", new { d.DeclaredDeductionsTotal, d.PrimaryCity, d.BreakEvenRentMonthly, d.Comparison.RecommendedRegime, d.Comparison.AnnualSavings });
    }

    [Fact]
    public async Task HraAnalysis_IsUnchanged()
    {
        var h = await _host.QueryAsync(new GetHraAnalysisQuery(TaxYear));
        SnapshotAssert.MatchesJson("hra-analysis", new { h.Months, h.Scenarios, h.TotalHraExemption, h.MaxAnnualExemption, h.ThresholdMonthlyRent, h.BreakEvenMonthlyRent, h.AnalysisCity });
    }

    [Fact]
    public async Task Planner_IsUnchanged()
    {
        var p = await _host.QueryAsync(new GetPlannerQuery(TaxYear));
        SnapshotAssert.MatchesJson("planner", new
        {
            p.Headrooms,
            Suggestions = p.Suggestions.Select(s => new { s.Suggestion, s.Status }),
            p.MonthlyCashflow,
            p.AdvanceTaxMilestones,
        });
    }

    [Fact]
    public async Task Scenarios_AreUnchanged() =>
        SnapshotAssert.MatchesJson("scenarios", (await _host.QueryAsync(new GetScenariosQuery(TaxYear))).Saved.Select(s => s.Result));

    [Fact]
    public async Task WhatIfPreviews_AreUnchanged()
    {
        WhatIfPreviewRequest Request(long? scenarioId) => new(
            TaxYear, MonthlyRent: 70_000m, City: "Mumbai",
            Sec123: 150_000m, Sec124OwnNps: 50_000m, Sec126Self: 25_000m, Sec126Parents: 0m,
            ParentsSenior: false, Sec133: 10_000m, HomeLoanInterest: 0m, OtherTaxableIncome: 20_000m, TdsPaid: 300_000m,
            ScenarioId: scenarioId);

        SnapshotAssert.MatchesJson("whatif-baseline", await _host.QueryAsync(new PreviewWhatIfQuery(Request(null))));
        SnapshotAssert.MatchesJson("whatif-offer-scenario", await _host.QueryAsync(new PreviewWhatIfQuery(Request(_offerScenarioId))));
        SnapshotAssert.MatchesJson("whatif-hike-scenario", await _host.QueryAsync(new PreviewWhatIfQuery(Request(_hikeScenarioId))));
    }

    [Fact]
    public async Task YoYProjection_IsUnchanged() =>
        SnapshotAssert.MatchesJson("yoy", await _host.QueryAsync(new SimulateYoYQuery(TaxYear, 5, 10m, HikeBasis.BaseSalary, 5m, 10m)));

    [Fact]
    public async Task CsvExports_AreUnchanged()
    {
        SnapshotAssert.MatchesText("export-tax", "csv", await _host.QueryAsync(new ExportTaxComparisonCsvQuery(TaxYear)));
        SnapshotAssert.MatchesText("export-hra", "csv", await _host.QueryAsync(new ExportHraCsvQuery(TaxYear)));
        SnapshotAssert.MatchesText("export-scenarios", "csv", await _host.QueryAsync(new ExportScenariosCsvQuery(TaxYear)));
        SnapshotAssert.MatchesText("export-yoy", "csv", await _host.QueryAsync(new ExportYoYCsvQuery(new SimulateYoYQuery(TaxYear, 5, 10m, HikeBasis.BaseSalary, 5m, 10m))));
    }
}