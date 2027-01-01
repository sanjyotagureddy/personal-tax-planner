using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;

namespace TaxPlanner.Domain.Tests;

public class GoldenAndBoundaryTests
{
    private static TaxRuleProfile LoadTy2026Rule() => TestRules.Load();

    private static SalaryPeriod SyntheticSeedPeriod() =>
        SalaryPeriod.FromSimple(
            employerName: "Synthetic Corp",
            startDate: new DateOnly(2026, 4, 1),
            endDate: new DateOnly(2027, 3, 31),
            basic: 2_000_000m,
            basket: 1_027_196m,
            hra: 2_787_196m,
            employerPf: 240_000m,
            gratuity: 145_608m,
            employerNps: 0m,
            employeePf: 0m,
            professionalTaxAnnual: 2_500m);

    private static TaxCalculationInput SyntheticInput(
        TaxRuleProfile rule,
        decimal monthlyRent = 0m,
        string city = "Bengaluru",
        SalaryPeriod? periodOverride = null,
        decimal sec123Manual = 150_000m,
        bool autoIncludeEmployeePf = false)
    {
        var period = periodOverride ?? SyntheticSeedPeriod();
        var rent = monthlyRent > 0m
            ? new List<RentPeriod> { new(new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), city, monthlyRent, LandlordPanAvailable: true) }
            : [];

        return new TaxCalculationInput(
            TaxYear: "2026-27",
            IsGovernmentEmployer: false,
            SalaryPeriods: [period],
            RentPeriods: rent,
            Deductions: sec123Manual > 0m ? [new DeductionItem(DeductionCategory.Sec123, sec123Manual, sec123Manual)] : [],
            OtherTaxableIncome: 0m,
            TdsPaid: 0m,
            EmployerExcessAccretion: 0m,
            RuleProfile: rule,
            AutoIncludeEmployeePfInSec123: autoIncludeEmployeePf);
    }

    [Fact]
    public void SyntheticSeedProfile_MatchesExactTotalsAndRatios()
    {
        var rule = LoadTy2026Rule();
        var summary = SalaryCalculator.SummarizePeriods("2026-27", [SyntheticSeedPeriod()], rule);

        Assert.Equal(3_027_196m, summary.Wages);
        Assert.Equal(5_814_392m, summary.BaseSalaryGross);
        Assert.Equal(6_054_392m, summary.Remuneration);
        Assert.Equal(6_200_000m, summary.AnnualCtc);
        Assert.DoesNotContain(summary.Warnings, w => w.Code == "WageRuleBreach");
    }

    [Fact]
    public void GoldenCase_NewRegime_NoHra()
    {
        var rule = LoadTy2026Rule();
        var result = TaxEngine.Compare(SyntheticInput(rule, monthlyRent: 0m));

        Assert.Equal(5_739_390m, result.NewRegime.TaxableIncomeRounded);
        Assert.Equal(1_489_280m, result.NewRegime.TotalTaxRounded);
        Assert.Equal(TaxRegime.New, result.RecommendedRegime);
    }

    [Fact]
    public void GoldenCase_OldRegime_NoHra()
    {
        var rule = LoadTy2026Rule();
        var result = TaxEngine.Compare(SyntheticInput(rule, monthlyRent: 0m));

        Assert.Equal(5_611_890m, result.OldRegime.TaxableIncomeRounded);
        Assert.Equal(1_711_500m, result.OldRegime.TotalTaxRounded);
    }

    [Fact]
    public void GoldenCase_OldRegime_MaxHraInBengaluru()
    {
        var rule = LoadTy2026Rule();
        var result = TaxEngine.Compare(SyntheticInput(rule, monthlyRent: 100_000m, city: "Bengaluru"));

        Assert.Equal(1_000_000m, result.OldRegime.HraExemption);
        Assert.Equal(4_611_890m, result.OldRegime.TaxableIncomeRounded);
        Assert.Equal(1_243_910m, result.OldRegime.TotalTaxRounded);
        Assert.Equal(TaxRegime.Old, result.RecommendedRegime);
    }

    [Fact]
    public void GoldenCase_NewRegime_EmployerNps14_TriggersWageRuleWarning()
    {
        var rule = LoadTy2026Rule();
        var periodWithNps = SalaryPeriod.FromSimple(
            employerName: "Synthetic Corp",
            startDate: new DateOnly(2026, 4, 1),
            endDate: new DateOnly(2027, 3, 31),
            basic: 2_000_000m,
            basket: 1_027_196m - 280_000m,
            hra: 2_787_196m,
            employerPf: 240_000m,
            gratuity: 145_608m,
            employerNps: 280_000m,
            employeePf: 0m,
            professionalTaxAnnual: 2_500m);

        var result = TaxEngine.Compare(SyntheticInput(rule, periodOverride: periodWithNps));

        Assert.Equal(5_459_390m, result.NewRegime.TaxableIncomeRounded);
        Assert.Equal(1_393_180m, result.NewRegime.TotalTaxRounded);
        Assert.Contains(result.SharedWarnings, w => w.Code == "WageRuleBreach");
        // Verify warn-only: Basic & Basket were NOT auto-rebalanced
        Assert.Equal(2_000_000m, result.SalarySummary.Basic);
        Assert.Equal(747_196m, result.SalarySummary.Basket);
        // Verify Old Regime caps private employer NPS at 10% (200,000), not 14% (280,000)
        var oldNpsLine = Assert.Single(result.OldRegime.DeductionLines, d => d.Category == DeductionCategory.Sec124EmployerNps);
        Assert.Equal(200_000m, oldNpsLine.Allowed);
    }

    [Fact]
    public void GoldenCase_BreakEvenMonthlyRent_Matches57699()
    {
        var rule = LoadTy2026Rule();
        var input = SyntheticInput(rule, monthlyRent: 0m, city: "Bengaluru");
        var solved = TaxEngine.SolveBreakEvenMonthlyRent(input, "Bengaluru");

        Assert.NotNull(solved);
        Assert.Equal(57_699m, solved!.Value.BreakEvenMonthlyRent);
        Assert.Equal(5_119_500m, solved.Value.ComparisonAtBreakEven.OldRegime.TaxableIncomeRounded);
        Assert.Equal(1_489_280m, solved.Value.ComparisonAtBreakEven.OldRegime.TotalTaxRounded);
        Assert.Equal(1_489_280m, solved.Value.ComparisonAtBreakEven.NewRegime.TotalTaxRounded);
        Assert.Equal(51_185m, solved.Value.ComparisonAtBreakEven.OldRegime.SurchargeMarginalRelief);
    }

    [Theory]
    [InlineData(1_200_000, TaxRegime.New, 1_200_000, 0)]
    [InlineData(1_210_000, TaxRegime.New, 1_210_000, 10_400)]
    [InlineData(1_270_000, TaxRegime.New, 1_270_000, 72_800)]
    [InlineData(1_275_000, TaxRegime.New, 1_275_000, 74_100)]
    [InlineData(5_000_000, TaxRegime.New, 5_000_000, 1_123_200)]
    [InlineData(5_010_000, TaxRegime.New, 5_010_000, 1_133_600)]
    [InlineData(5_100_000, TaxRegime.Old, 5_100_000, 1_469_000)]
    [InlineData(1_200_004, TaxRegime.New, 1_200_000, 0)]
    [InlineData(1_200_005, TaxRegime.New, 1_200_010, 10)]
    public void BoundaryTests_RebateSurchargeAndSec516Rounding(
        decimal targetTaxableIncome,
        TaxRegime regime,
        decimal expectedTiRounded,
        decimal expectedTotalTax)
    {
        var rule = LoadTy2026Rule();
        var stdDed = regime == TaxRegime.New ? rule.NewRegime.StandardDeduction : rule.OldRegime.StandardDeduction;
        var gross = targetTaxableIncome + stdDed;
        var period = SalaryPeriod.FromSimple("Test Co", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31),
            basic: gross, basket: 0m, hra: 0m, employerPf: 0m, gratuity: 0m, professionalTaxAnnual: 0m);

        var input = new TaxCalculationInput(
            "2026-27", false, [period], [], [], 0m, 0m, 0m, rule, AutoIncludeEmployeePfInSec123: false);

        var cmp = TaxEngine.Compare(input);
        var actual = regime == TaxRegime.New ? cmp.NewRegime : cmp.OldRegime;

        Assert.Equal(expectedTiRounded, actual.TaxableIncomeRounded);
        Assert.Equal(expectedTotalTax, actual.TotalTaxRounded);
    }

    [Fact]
    public void EmployerContributionCap_FlagsExcessAbove750k()
    {
        var rule = LoadTy2026Rule();
        var period = SalaryPeriod.FromSimple("High Co", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31),
            basic: 3_000_000m, basket: 1_000_000m, hra: 2_000_000m, employerPf: 360_000m, gratuity: 192_400m, employerNps: 420_000m);

        var result = TaxEngine.Compare(SyntheticInput(rule, periodOverride: period));

        Assert.Equal(30_000m, result.SalarySummary.EmployerContributionExcess);
        Assert.Equal(30_000m, result.NewRegime.EmployerPerquisiteExcess);
        Assert.Contains(result.SharedWarnings, w => w.Code == "EmployerContributionCapExceeded");
    }

    [Fact]
    public void HikeSolver_ProportionalAndFixedGratuity()
    {
        var rule = LoadTy2026Rule();
        var baselinePeriod = SyntheticSeedPeriod();
        var baselineInput = SyntheticInput(rule, periodOverride: baselinePeriod);

        var propBase = HikeSolver.Solve(baselineInput, baselinePeriod,
            new HikeScenarioRequest("10% Base", HikeBasis.BaseSalary, 10m, null, ComponentMode.Proportional));
        var propCtc = HikeSolver.Solve(baselineInput, baselinePeriod,
            new HikeScenarioRequest("10% CTC", HikeBasis.Ctc, 10m, null, ComponentMode.Proportional));

        Assert.Equal(6_820_000m, propBase.RevisedSummary.AnnualCtc);
        Assert.Equal(6_820_000m, propCtc.RevisedSummary.AnnualCtc);
        Assert.Equal(6_395_831m, propBase.RevisedSummary.BaseSalaryGross);

        var fixedLocks = new Dictionary<SalaryComponentCode, decimal> { [SalaryComponentCode.Gratuity] = 145_608m };
        var fixedBase = HikeSolver.Solve(baselineInput, baselinePeriod,
            new HikeScenarioRequest("10% Base Fixed Grat", HikeBasis.BaseSalary, 10m, null, ComponentMode.Custom, fixedLocks));
        var fixedCtc = HikeSolver.Solve(baselineInput, baselinePeriod,
            new HikeScenarioRequest("10% CTC Fixed Grat", HikeBasis.Ctc, 10m, null, ComponentMode.Custom, fixedLocks, SalaryComponentCode.Basket));

        Assert.NotEqual(fixedBase.RevisedSummary.AnnualCtc, fixedCtc.RevisedSummary.AnnualCtc);
        Assert.Equal(6_820_000m, fixedCtc.RevisedSummary.AnnualCtc);
    }

    [Fact]
    public void TaxEngine_NoIncomeYear_ComputesZeroTaxWithoutErrors()
    {
        var rule = LoadTy2026Rule();
        var empty = new TaxCalculationInput("2026-27", false, [], [], [], 0m, 0m, 0m, rule);
        var result = TaxEngine.Compare(empty);

        Assert.False(result.ActiveSources.HasAnyIncome);
        Assert.Equal("No Income", result.ActiveSources.BadgeLabel);
        Assert.Equal(0m, result.NewRegime.TotalTaxRounded);
        Assert.Equal(0m, result.OldRegime.TotalTaxRounded);
    }

    [Fact]
    public void EpfStatutoryCeiling_CapsEmployerPfAt25kPerMonth()
    {
        var rule = LoadTy2026Rule();
        var capped = SalaryCalculator.CalculateAnnualEmployerPf(2_000_000m, PfCalculationMode.StatutoryCeiling, 0.12m, rule);
        var uncapped = SalaryCalculator.CalculateAnnualEmployerPf(2_000_000m, PfCalculationMode.PercentOfBasic, 0.12m, rule);

        Assert.Equal(36_000m, capped); // 25,000 * 12 * 12%
        Assert.Equal(240_000m, uncapped);
    }

    [Fact]
    public void SuggestionEngine_AndRentScenarios_UseFullTaxEngine()
    {
        var rule = LoadTy2026Rule();
        var input = SyntheticInput(rule, monthlyRent: 0m, city: "Bengaluru", sec123Manual: 0m);
        var cmp = TaxEngine.Compare(input);
        var suggestions = SuggestionEngine.Generate(input, cmp);

        Assert.Contains(suggestions, s => s.RuleKey == "regime-selection" && s.EstimatedTaxSaving == cmp.AnnualSavings);
        Assert.Contains(suggestions, s => s.RuleKey == "sec124-employer-nps" && s.EstimatedTaxSaving > 0m);
        Assert.Contains(suggestions, s => s.RuleKey == "sec123-headroom");
        Assert.Contains(suggestions, s => s.RuleKey == "sec124-own-nps");

        var breakEven = TaxEngine.SolveBreakEvenMonthlyRent(input, "Bengaluru")!.Value.BreakEvenMonthlyRent;
        var curve = HraCalculator.BuildRentScenarios(input, "Bengaluru", 0m, breakEven);
        Assert.True(curve.Count >= 5);
        Assert.Contains(curve, p => p.Label.Contains("Break-even"));
        Assert.Contains(curve, p => p.Label.Contains("Formula Max"));
    }

    [Fact]
    public void YoYSimulator_CompoundsAndDetectsSurchargeAndCapMilestones()
    {
        var rule = LoadTy2026Rule();
        var input = SyntheticInput(rule, monthlyRent: 60_000m, city: "Bengaluru");
        var rows = YoYSimulator.Simulate(input, new YoYSimulationRequest(
            BaseTaxYear: "2026-27",
            Years: 6,
            AnnualHikePercent: 10m,
            Basis: HikeBasis.Ctc,
            AnnualRentIncreasePercent: 5m,
            EmployerNpsRatePercent: 14m));

        Assert.Equal(7, rows.Count); // Year 0..6
        Assert.Equal("2026-27", rows[0].TaxYearLabel);
        Assert.Equal("2032-33", rows[6].TaxYearLabel);
        Assert.True(rows[6].AnnualCtc > rows[0].AnnualCtc * 1.7m);
        Assert.True(rows[6].CumulativeTakeHome > rows[5].CumulativeTakeHome);
        Assert.Contains(rows.SelectMany(r => r.Milestones), m => m.Contains("₹7.5L cap hit") || m.Contains("surcharge"));
    }
}
