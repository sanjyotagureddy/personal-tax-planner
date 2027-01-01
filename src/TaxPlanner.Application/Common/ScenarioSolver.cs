using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Common;

/// <summary>Turns a saved hike/offer scenario into a solved salary structure and tax comparison.</summary>
public static class ScenarioSolver
{
    public static HikeScenarioResult? Solve(TaxCalculationInput input, PersistedScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(scenario);
        var baseline = HikeSolver.SelectBaselinePeriod(input.SalaryPeriods);
        if (baseline is null)
            return null;

        var fixedLocks = new Dictionary<SalaryComponentCode, decimal>();
        if (scenario.LockGratuity)
            fixedLocks[SalaryComponentCode.Gratuity] = SalaryCalculator.SumComponent(baseline, SalaryComponentCode.Gratuity);
        if (scenario.LockedBasic.HasValue)
            fixedLocks[SalaryComponentCode.Basic] = scenario.LockedBasic.Value;
        if (scenario.LockedHra.HasValue)
            fixedLocks[SalaryComponentCode.Hra] = scenario.LockedHra.Value;
        if (scenario.LockedEmployerPf.HasValue)
            fixedLocks[SalaryComponentCode.EmployerPf] = scenario.LockedEmployerPf.Value;

        if (scenario.EmployerNpsRatePercent > 0m)
        {
            var baseFactor = ScaleFactor(input, scenario, baseline);
            var estimatedBasic = RoundingHelper.RoundRupee(SalaryCalculator.SumComponent(baseline, SalaryComponentCode.Basic) * baseFactor);
            var npsAmount = RoundingHelper.RoundRupee(estimatedBasic * (scenario.EmployerNpsRatePercent / 100m));
            var estimatedBasket = RoundingHelper.RoundRupee(SalaryCalculator.SumComponent(baseline, SalaryComponentCode.Basket) * baseFactor);
            fixedLocks[SalaryComponentCode.EmployerNps] = npsAmount;
            fixedLocks[SalaryComponentCode.Basket] = estimatedBasket - npsAmount;
        }

        var request = new HikeScenarioRequest(
            Name: string.IsNullOrWhiteSpace(scenario.Name) ? "Scenario" : scenario.Name.Trim(),
            Basis: scenario.Basis,
            HikePercent: scenario.HikePercent,
            TargetAmount: scenario.TargetAmount,
            ComponentMode: fixedLocks.Count > 0 ? ComponentMode.Custom : scenario.ComponentMode,
            FixedOrOverrideAmounts: fixedLocks.Count > 0 ? fixedLocks : null,
            BalancingComponent: scenario.BalancingComponent,
            EffectiveDate: scenario.EffectiveDate,
            Bonuses: BonusFor(scenario) is { } bonus ? [bonus] : null);

        return HikeSolver.Solve(input, baseline, request);
    }

    public static BonusItem? BonusFor(PersistedScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        return scenario.BonusAmount > 0m
            ? new BonusItem(
                string.IsNullOrWhiteSpace(scenario.BonusLabel) ? PlanningDefaults.BonusLabel : scenario.BonusLabel.Trim(),
                scenario.BonusAmount,
                scenario.EffectiveDate ?? TaxYear.Parse(scenario.TaxYear).StartDate)
            : null;
    }

    /// <summary>Approximate growth factor of the baseline, used to size the Employer NPS carve-out before solving.</summary>
    private static decimal ScaleFactor(TaxCalculationInput input, PersistedScenario scenario, SalaryPeriod baseline)
    {
        if (!scenario.TargetAmount.HasValue)
            return 1m + ((scenario.HikePercent ?? 0m) / 100m);

        var taxYear = TaxYear.Parse(scenario.TaxYear);
        var fullYearBaseline = baseline with { StartDate = taxYear.StartDate, EndDate = taxYear.EndDate };
        var summary = SalaryCalculator.SummarizePeriods(scenario.TaxYear, [fullYearBaseline], input.RuleProfile);
        var current = scenario.Basis == HikeBasis.BaseSalary ? summary.BaseSalaryGross : summary.AnnualCtc;
        return current > 0m ? scenario.TargetAmount.Value / current : 1m;
    }
}