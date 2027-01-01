using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tests;

/// <summary>Targeted edge-case tests covering split-year HRA, suggestion compliance alerts and solver edge cases.</summary>
public sealed class DomainGapTests
{
    private static readonly TaxYear Ty2026 = TaxYear.Parse("2026-27");

    private static SalaryPeriod BaselineSalary() =>
        SalaryPeriod.FromSimple(
            "Synthetic Corp",
            Ty2026.StartDate,
            Ty2026.EndDate,
            basic: 2_000_000m,
            basket: 1_027_196m,
            hra: 2_787_196m,
            employerPf: 240_000m,
            gratuity: 145_608m);

    [Fact]
    public void HraCalculator_SplitRentAndGapMonth_AppliesCityRulesPerMonth()
    {
        var rule = TestRules.Load();
        var rents = new List<RentPeriod>
        {
            // Apr–Jun (3 months) in non-metro (40% cap) at ₹60k/mo
            new(new DateOnly(2026, 4, 1), new DateOnly(2026, 6, 30), "Jaipur", 60_000m),
            // Jul–Aug: gap month (no rent => ₹0)
            // Sep–Mar (7 months) in Rule 279 metro (50% cap) at ₹100k/mo
            new(new DateOnly(2026, 9, 1), new DateOnly(2027, 3, 31), "Pune", 100_000m),
        };

        var (months, total) = HraCalculator.CalculateMonthly(Ty2026.ToString(), [BaselineSalary()], rents, rule);

        Assert.Equal(12, months.Count);
        Assert.All(months.Where(m => m.Month is 4 or 5 or 6), m => Assert.False(m.IsMetro));
        Assert.All(months.Where(m => m.Month is 7 or 8), m => Assert.Equal(0m, m.Exemption));
        Assert.All(months.Where(m => m.Month >= 9 || m.Month <= 3), m => Assert.True(m.IsMetro));
        Assert.True(total > 0m);
        Assert.Equal(Math.Round(months.Sum(m => m.Exemption), 0, MidpointRounding.AwayFromZero), total);
    }

    [Fact]
    public void SuggestionEngine_FlagsMissingPanAndTdsShortfall_WithoutSilentChanges()
    {
        var rule = TestRules.Load();
        var input = new TaxCalculationInput(
            TaxYear: Ty2026.ToString(),
            IsGovernmentEmployer: false,
            SalaryPeriods: [BaselineSalary()],
            RentPeriods: [new RentPeriod(Ty2026.StartDate, Ty2026.EndDate, "Pune", 50_000m, LandlordRelationship.Unrelated, LandlordPanAvailable: false)],
            Deductions: [],
            OtherTaxableIncome: 0m,
            TdsPaid: 0m,
            EmployerExcessAccretion: 0m,
            RuleProfile: rule);

        var cmp = TaxEngine.Compare(input);
        var suggestions = SuggestionEngine.Generate(input, cmp);

        Assert.Contains(suggestions, s => s.RuleKey == "hra-pan-compliance");
        Assert.Contains(suggestions, s => s.RuleKey == "tds-advance-tax-gap" && s.CashOutlay == cmp.NewRegime.TotalTaxRounded);
    }

    [Fact]
    public void HikeSolver_NegativeBalancingComponent_FlagsError_AndPartialYearProrates()
    {
        var rule = TestRules.Load();
        var baseline = BaselineSalary();
        var input = new TaxCalculationInput(Ty2026.ToString(), false, [baseline], [], [], 0m, 0m, 0m, rule);

        // Lock Basic & HRA above target CTC so Basket must go negative.
        var impossible = HikeSolver.Solve(input, baseline, new HikeScenarioRequest(
            "Impossible CTC",
            HikeBasis.Ctc,
            HikePercent: null,
            TargetAmount: 3_000_000m,
            ComponentMode: ComponentMode.Custom,
            FixedOrOverrideAmounts: new Dictionary<SalaryComponentCode, decimal>
            {
                [SalaryComponentCode.Basic] = 2_000_000m,
                [SalaryComponentCode.Hra] = 2_500_000m,
            },
            BalancingComponent: SalaryComponentCode.Basket));
        Assert.Contains(impossible.Warnings, w => w.Code == "NegativeComponentBalance" && w.Severity == WarningSeverity.Error);

        // Mid-year 20% hike effective 1 Oct (6 months old + 6 months new) yields lower annual tax than full-year 20% hike.
        var fullYear = HikeSolver.Solve(input, baseline, new HikeScenarioRequest("Full 20%", HikeBasis.Ctc, 20m, null, ComponentMode.Proportional));
        var midYear = HikeSolver.Solve(input, baseline, new HikeScenarioRequest("Mid 20%", HikeBasis.Ctc, 20m, null, ComponentMode.Proportional, EffectiveDate: new DateOnly(2026, 10, 1)));
        Assert.True(midYear.TaxResult.NewRegime.TotalTaxRounded < fullYear.TaxResult.NewRegime.TotalTaxRounded);
    }

    [Fact]
    public void HikeSolver_TwoSalaryPeriods_SelectsCurrentEmployerAnnualisesAndKeepsPrevious()
    {
        var rule = TestRules.Load();
        var prevEmployer = SalaryPeriod.FromSimple(
            "Previous Corp", new DateOnly(2026, 4, 1), new DateOnly(2026, 9, 30),
            basic: 1_200_000m, basket: 600_000m, hra: 600_000m, employerPf: 144_000m, gratuity: 86_580m, isPreviousEmployer: true);
        var currentEmployer = SalaryPeriod.FromSimple(
            "Current Corp", new DateOnly(2026, 10, 1), new DateOnly(2027, 3, 31),
            basic: 2_000_000m, basket: 1_000_000m, hra: 1_000_000m, employerPf: 240_000m, gratuity: 144_300m, isPreviousEmployer: false);

        var selected = HikeSolver.SelectBaselinePeriod([prevEmployer, currentEmployer]);
        Assert.NotNull(selected);
        Assert.Equal("Current Corp", selected.EmployerName);

        var input = new TaxCalculationInput(Ty2026.ToString(), false, [prevEmployer, currentEmployer], [], [], 0m, 0m, 0m, rule);
        var solved = HikeSolver.Solve(input, selected, new HikeScenarioRequest("10% Hike", HikeBasis.Ctc, 10m, null, ComponentMode.Proportional));

        // Baseline must be annualised (full-year Current Corp CTC, not halved to 6 months).
        Assert.Equal(4_384_300m, solved.BaselineSummary.AnnualCtc);
        Assert.Equal(4_822_730m, solved.RevisedSummary.AnnualCtc);

        // Previous employer period Apr–Sep must be preserved in TaxResult calculation.
        var aprBasic = solved.TaxResult.HraMonthlyBreakdowns.First(m => m.Month == 4).EligibleSalary;
        Assert.Equal(100_000m, aprBasic); // Previous Corp 12L / 12
    }

    [Fact]
    public void HikeSolver_TwoSalaryPeriods_ZeroPercentHike_ChangesNothing()
    {
        var rule = TestRules.Load();
        var prevEmployer = SalaryPeriod.FromSimple(
            "Previous Corp", new DateOnly(2026, 4, 1), new DateOnly(2026, 9, 30),
            basic: 1_200_000m, basket: 600_000m, hra: 600_000m, employerPf: 144_000m, gratuity: 86_580m, isPreviousEmployer: true);
        var currentEmployer = SalaryPeriod.FromSimple(
            "Current Corp", new DateOnly(2026, 10, 1), new DateOnly(2027, 3, 31),
            basic: 2_000_000m, basket: 1_000_000m, hra: 1_000_000m, employerPf: 240_000m, gratuity: 144_300m, isPreviousEmployer: false);

        var selected = HikeSolver.SelectBaselinePeriod([prevEmployer, currentEmployer]);
        Assert.NotNull(selected);
        Assert.Equal("Current Corp", selected.EmployerName);

        var input = new TaxCalculationInput(Ty2026.ToString(), false, [prevEmployer, currentEmployer], [], [], 0m, 0m, 0m, rule);
        var solved = HikeSolver.Solve(input, selected, new HikeScenarioRequest("0% Hike", HikeBasis.Ctc, 0m, null, ComponentMode.Proportional));

        Assert.Equal(0m, solved.BaseChangeAmount);
        Assert.Equal(0m, solved.CtcChangeAmount);
        Assert.Equal(0m, solved.IncrementalTax);
        Assert.Equal(0m, solved.AnnualPostTaxIncrement);
        Assert.Equal(0m, solved.MonthlyPostTaxIncrement);
        Assert.Equal(0m, solved.PostEffectiveMonthlyIncrement);
        Assert.Equal(solved.BaselineTax.NewRegime.TotalTaxRounded, solved.TaxResult.NewRegime.TotalTaxRounded);
        Assert.Equal(solved.BaselineTax.OldRegime.TotalTaxRounded, solved.TaxResult.OldRegime.TotalTaxRounded);
        Assert.Equal(100_000m, solved.TaxResult.HraMonthlyBreakdowns.First(m => m.Month == 4).EligibleSalary);
    }

    [Fact]
    public void HikeSolver_ZeroPercentHikeWithOtherCtc_LeavesBasketAndTaxUnchanged()
    {
        var rule = TestRules.Load();
        var period = new SalaryPeriod(
            "Other CTC Corp",
            Ty2026.StartDate,
            Ty2026.EndDate,
            IsPreviousEmployer: false,
            PfCalculationMode.PercentOfBasic,
            0.12m,
            0.0481m,
            0.50m,
            2_500m,
            [
                new(SalaryComponentCode.Basic, "Basic Salary", 2_000_000m, PaidMonthly: true, Taxable: true, PfBasis: true, HraBasis: true),
                new(SalaryComponentCode.Basket, "Basket of Allowances", 1_000_000m, PaidMonthly: true, Taxable: true),
                new(SalaryComponentCode.Hra, "HRA", 1_000_000m, PaidMonthly: true, Taxable: true),
                new(SalaryComponentCode.EmployerPf, "Employer PF", 240_000m, PaidMonthly: false, Taxable: false),
                new(SalaryComponentCode.Gratuity, "Gratuity", 144_300m, PaidMonthly: false, Taxable: false),
                new(SalaryComponentCode.OtherCtc, "Other Non-Cash CTC", 100_000m, PaidMonthly: false, Taxable: false),
            ]);

        var input = new TaxCalculationInput(Ty2026.ToString(), false, [period], [], [], 0m, 0m, 0m, rule);
        var solved = HikeSolver.Solve(input, period, new HikeScenarioRequest("0% Hike", HikeBasis.Ctc, 0m, null, ComponentMode.Proportional));

        Assert.Equal(1_000_000m, solved.RevisedSummary.Basket);
        Assert.Equal(0m, solved.RevisedSummary.OtherCash);
        Assert.Equal(100_000m, solved.RevisedSummary.OtherCtc);
        Assert.Equal(solved.BaselineTax.NewRegime.TotalTaxRounded, solved.TaxResult.NewRegime.TotalTaxRounded);
        Assert.Equal(solved.BaselineTax.OldRegime.TotalTaxRounded, solved.TaxResult.OldRegime.TotalTaxRounded);
        Assert.Equal(0m, solved.IncrementalTax);
    }

    [Fact]
    public void HikeSolver_PreservesOtherCtcAndCustomComponentFlags()
    {
        var rule = TestRules.Load();
        var period = new SalaryPeriod(
            "Custom Flag Corp",
            Ty2026.StartDate,
            Ty2026.EndDate,
            IsPreviousEmployer: false,
            PfCalculationMode.PercentOfBasic,
            0.12m,
            0.0481m,
            0.50m,
            2_500m,
            [
                new(SalaryComponentCode.Basic, "Core Base Pay", 2_000_000m, PaidMonthly: true, Taxable: true, PfBasis: true, HraBasis: true, IsFixed: true),
                new(SalaryComponentCode.Basket, "Flexi Basket", 1_000_000m, PaidMonthly: true, Taxable: true, IsFixed: false),
                new(SalaryComponentCode.Hra, "HRA", 1_000_000m, PaidMonthly: true, Taxable: true, HraBasis: false, IsFixed: false),
                new(SalaryComponentCode.EmployerPf, "Company EPF", 240_000m, PaidMonthly: false, Taxable: false),
                new(SalaryComponentCode.Gratuity, "Gratuity", 144_300m, PaidMonthly: false, Taxable: false),
                new(SalaryComponentCode.OtherCtc, "Retention ESOP Pool", 500_000m, PaidMonthly: false, Taxable: false, IsFixed: true),
            ]);

        var input = new TaxCalculationInput(Ty2026.ToString(), false, [period], [], [], 0m, 0m, 0m, rule);
        var solved = HikeSolver.Solve(input, period, new HikeScenarioRequest("10% Hike", HikeBasis.Ctc, 10m, null, ComponentMode.Proportional));

        var otherCtc = Assert.Single(solved.RevisedPeriod.Components, c => c.Code == SalaryComponentCode.OtherCtc);
        Assert.Equal("Retention ESOP Pool", otherCtc.Label);
        Assert.Equal(550_000m, otherCtc.AnnualAmount);
        Assert.False(otherCtc.PaidMonthly);
        Assert.False(otherCtc.Taxable);
        Assert.True(otherCtc.IsFixed);

        var basic = Assert.Single(solved.RevisedPeriod.Components, c => c.Code == SalaryComponentCode.Basic);
        Assert.Equal("Core Base Pay", basic.Label);
        Assert.True(basic.IsFixed);
        Assert.Equal(0m, solved.RevisedSummary.OtherCash);
        Assert.Equal(550_000m, solved.RevisedSummary.OtherCtc);
    }

    [Fact]
    public void HikeSolver_NeverBalancesIntoLockedComponent_FallsBackOrWarns()
    {
        var rule = TestRules.Load();
        var baseline = BaselineSalary();
        var input = new TaxCalculationInput(Ty2026.ToString(), false, [baseline], [], [], 0m, 0m, 0m, rule);

        // Lock Basket (preferred balancer): solver must preserve Basket and balance into another unlocked component.
        var substituted = HikeSolver.Solve(input, baseline, new HikeScenarioRequest(
            "Lock Basket",
            HikeBasis.Ctc,
            HikePercent: null,
            TargetAmount: 7_000_000m,
            ComponentMode: ComponentMode.Custom,
            FixedOrOverrideAmounts: new Dictionary<SalaryComponentCode, decimal>
            {
                [SalaryComponentCode.Basket] = 1_000_000m,
            },
            BalancingComponent: SalaryComponentCode.Basket));

        Assert.Equal(1_000_000m, substituted.RevisedSummary.Basket);
        Assert.Equal(7_000_000m, substituted.RevisedSummary.AnnualCtc);
        Assert.Contains(substituted.Warnings, w => w.Code == "BalancerSubstituted");

        // Lock ALL cash balancing components: none may be altered and a warning must be emitted.
        var allLocked = HikeSolver.Solve(input, baseline, new HikeScenarioRequest(
            "All Locked",
            HikeBasis.Ctc,
            HikePercent: null,
            TargetAmount: 7_000_000m,
            ComponentMode: ComponentMode.Custom,
            FixedOrOverrideAmounts: new Dictionary<SalaryComponentCode, decimal>
            {
                [SalaryComponentCode.Basic] = 2_000_000m,
                [SalaryComponentCode.Basket] = 1_000_000m,
                [SalaryComponentCode.Hra] = 2_000_000m,
                [SalaryComponentCode.OtherCash] = 0m,
            },
            BalancingComponent: SalaryComponentCode.Basket));

        Assert.Equal(2_000_000m, allLocked.RevisedSummary.Basic);
        Assert.Equal(1_000_000m, allLocked.RevisedSummary.Basket);
        Assert.Equal(2_000_000m, allLocked.RevisedSummary.Hra);
        Assert.Equal(0m, allLocked.RevisedSummary.OtherCash);
        Assert.Contains(allLocked.Warnings, w => w.Code == "NoFreeBalancingComponent" && w.Severity == WarningSeverity.Warning);

        // Non-balanceable preferred balancer (OtherCtc) falls back to unlocked Basket instead of dropping delta.
        var nonBalanceable = HikeSolver.Solve(input, baseline, new HikeScenarioRequest(
            "Non-balanceable Preferred",
            HikeBasis.Ctc,
            HikePercent: null,
            TargetAmount: 7_000_000m,
            ComponentMode: ComponentMode.Custom,
            FixedOrOverrideAmounts: new Dictionary<SalaryComponentCode, decimal>
            {
                [SalaryComponentCode.Gratuity] = 145_608m,
            },
            BalancingComponent: SalaryComponentCode.OtherCtc));

        Assert.Equal(7_000_000m, nonBalanceable.RevisedSummary.AnnualCtc);
        Assert.Equal(0m, nonBalanceable.RevisedSummary.OtherCtc);
        Assert.Contains(nonBalanceable.Warnings, w => w.Code == "BalancerSubstituted");
    }

    [Fact]
    public void HikeSolver_StatutoryCeilingPf_Of36000Stays36000After10PercentHike()
    {
        var rule = TestRules.Load();
        var period = SalaryPeriod.FromSimple(
            "Cap Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 2_000_000m, basket: 1_000_000m, hra: 1_000_000m,
            employerPf: 36_000m, gratuity: 144_300m, employeePf: 36_000m,
            pfMode: PfCalculationMode.StatutoryCeiling, pfRate: 0.12m);
        var input = new TaxCalculationInput(Ty2026.ToString(), false, [period], [], [], 0m, 0m, 0m, rule);

        var solved = HikeSolver.Solve(input, period, new HikeScenarioRequest("10% Hike", HikeBasis.Ctc, 10m, null, ComponentMode.Proportional));

        Assert.Equal(36_000m, solved.RevisedSummary.EmployerPf);
        Assert.Equal(36_000m, solved.RevisedSummary.EmployeePf);
    }

    [Fact]
    public void HikeSolver_StatutoryCeilingPf_RecalculatesCapAndKeepsVoluntaryContribution()
    {
        var rule = TestRules.Load();
        // Rule cap: ₹25,000/mo = ₹3,00,000/yr → 12% = ₹36,000/yr max mandatory.
        // Basic ₹2,40,000 (below cap): mandatory PF = ₹28,800. Add ₹10,000 voluntary employee PF => ₹38,800.
        var belowCap = SalaryPeriod.FromSimple(
            "Cap Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 240_000m, basket: 120_000m, hra: 120_000m,
            employerPf: 28_800m, gratuity: 17_316m, employeePf: 38_800m,
            pfMode: PfCalculationMode.StatutoryCeiling, pfRate: 0.12m);
        var input = new TaxCalculationInput(Ty2026.ToString(), false, [belowCap], [], [], 0m, 0m, 0m, rule);

        // 50% hike pushes Basic from ₹2,40,000 to ₹3,60,000 (above ₹3,00,000 cap).
        var solved = HikeSolver.Solve(input, belowCap, new HikeScenarioRequest("50% Hike", HikeBasis.Ctc, 50m, null, ComponentMode.Proportional));

        Assert.Equal(360_000m, solved.RevisedSummary.Basic);
        Assert.Equal(36_000m, solved.RevisedSummary.EmployerPf); // Capped at ₹36,000, NOT ₹43,200
        Assert.Equal(46_000m, solved.RevisedSummary.EmployeePf); // ₹36,000 cap + ₹10,000 voluntary kept
    }

    [Fact]
    public void HikeSolver_MidYearHike_ReportsPostEffectiveMonthlySeparatelyFromFyGain()
    {
        var rule = TestRules.Load();
        var baseline = BaselineSalary();
        var input = new TaxCalculationInput(Ty2026.ToString(), false, [baseline], [], [], 0m, 0m, 0m, rule);

        var fullYear = HikeSolver.Solve(input, baseline, new HikeScenarioRequest("Full 20%", HikeBasis.Ctc, 20m, null, ComponentMode.Proportional));
        var midYear = HikeSolver.Solve(input, baseline, new HikeScenarioRequest("Mid 20%", HikeBasis.Ctc, 20m, null, ComponentMode.Proportional, EffectiveDate: new DateOnly(2026, 10, 1)));

        Assert.Equal(12, fullYear.EffectiveMonthCount);
        Assert.Equal(6, midYear.EffectiveMonthCount);
        Assert.Equal(fullYear.MonthlyPostTaxIncrement, midYear.PostEffectiveMonthlyIncrement);
        Assert.True(midYear.AnnualPostTaxIncrement < fullYear.AnnualPostTaxIncrement);
        Assert.True(midYear.PostEffectiveMonthlyIncrement > midYear.MonthlyPostTaxIncrement);
    }

    [Fact]
    public void SuggestionEngine_CalculatesSavingsAgainstCheaperRegimeAndLabelsZeroBenefit()
    {
        var rule = TestRules.Load();
        // Zero rent & zero deductions => New Regime is far cheaper than Old Regime.
        var input = new TaxCalculationInput(
            TaxYear: Ty2026.ToString(),
            IsGovernmentEmployer: false,
            SalaryPeriods: [BaselineSalary()],
            RentPeriods: [],
            Deductions: [],
            OtherTaxableIncome: 0m,
            TdsPaid: 0m,
            EmployerExcessAccretion: 0m,
            RuleProfile: rule);

        var cmp = TaxEngine.Compare(input);
        Assert.Equal(TaxRegime.New, cmp.RecommendedRegime);

        var suggestions = SuggestionEngine.Generate(input, cmp);
        var sec123 = Assert.Single(suggestions, s => s.RuleKey == "sec123-headroom");
        var ownNps = Assert.Single(suggestions, s => s.RuleKey == "sec124-own-nps");
        var sec126 = Assert.Single(suggestions, s => s.RuleKey == "sec126-self");

        Assert.Equal(0m, sec123.EstimatedTaxSaving);
        Assert.Contains("No benefit", sec123.Caveat, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0m, ownNps.EstimatedTaxSaving);
        Assert.Contains("No benefit", ownNps.Caveat, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0m, sec126.EstimatedTaxSaving);
        Assert.Contains("No benefit", sec126.Caveat, StringComparison.OrdinalIgnoreCase);

        // Employer NPS actually lowers New Regime (the cheaper regime), so its saving must equal BestTax(before) - BestTax(after).
        var empNps = Assert.Single(suggestions, s => s.RuleKey == "sec124-employer-nps");
        Assert.True(empNps.EstimatedTaxSaving > 0m);
    }
}
