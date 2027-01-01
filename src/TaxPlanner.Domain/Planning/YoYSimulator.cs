using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
using System.Globalization;

namespace TaxPlanner.Domain.Planning;

public sealed record YoYSimulationRequest(
    string BaseTaxYear,
    int Years,
    decimal AnnualHikePercent,
    HikeBasis Basis = HikeBasis.BaseSalary,
    decimal AnnualRentIncreasePercent = 0m,
    decimal EmployerNpsRatePercent = 0m);

public sealed record YoYProjectionRow(
    int YearOffset,
    string TaxYearLabel,
    decimal AnnualCtc,
    decimal BaseSalaryGross,
    decimal Basic,
    decimal MonthlyRent,
    decimal HraExemption,
    decimal OldTaxableIncome,
    decimal NewTaxableIncome,
    decimal OldTax,
    decimal NewTax,
    TaxRegime RecommendedRegime,
    decimal BestTax,
    decimal EffectiveTaxRate,
    decimal AnnualTakeHome,
    decimal MonthlyTakeHome,
    decimal CumulativeTakeHome,
    decimal YearlyTakeHomeIncrement,
    decimal YearlyTakeHomeGrowthPercent,
    List<string> Milestones);

public static class YoYSimulator
{
    public static List<YoYProjectionRow> Simulate(
        TaxCalculationInput baseInput,
        YoYSimulationRequest request)
    {
        if (baseInput.SalaryPeriods.Count == 0)
            return [];

        var years = Math.Clamp(request.Years, 1, 15);
        var baseTaxYear = TaxYear.Parse(request.BaseTaxYear);
        var rows = new List<YoYProjectionRow>(years + 1);

        var curPeriod = HikeSolver.SelectBaselinePeriod(baseInput.SalaryPeriods)!;
        var curRent = baseInput.RentPeriods.OrderByDescending(r => r.StartDate).FirstOrDefault();
        var baseMonthlyRent = curRent?.MonthlyRent ?? 0m;
        var city = curRent?.City ?? PlanningDefaults.City;

        TaxComparisonResult? prevTax = null;
        decimal prevTakeHome = 0m;
        decimal cumulativeTakeHome = 0m;

        for (var y = 0; y <= years; y++)
        {
            var fyLabel = baseTaxYear.AddYears(y).ToString();
            var projectedMonthlyRent = y == 0
                ? baseMonthlyRent
                : RoundingHelper.RoundRupee(baseMonthlyRent * Pow(1m + (request.AnnualRentIncreasePercent / 100m), y));

            if (y > 0)
            {
                var solved = HikeSolver.Solve(
                    baseInput with { SalaryPeriods = [curPeriod] },
                    curPeriod,
                    new HikeScenarioRequest(
                        Name: fyLabel,
                        Basis: request.Basis,
                        HikePercent: request.AnnualHikePercent,
                        TargetAmount: null,
                        ComponentMode: ComponentMode.Proportional));
                curPeriod = solved.RevisedPeriod;
            }

            // Optionally apply Employer NPS carve-out once if requested (year 1+ or already in baseline)
            var evalPeriod = curPeriod;
            if (request.EmployerNpsRatePercent > 0m)
            {
                var basic = SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.Basic);
                var basket = SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.Basket);
                var curNps = SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.EmployerNps);
                var targetNps = RoundingHelper.RoundRupee(basic * (request.EmployerNpsRatePercent / 100m));
                var delta = targetNps - curNps;
                if (delta > 0m && basket >= delta)
                {
                    evalPeriod = SalaryPeriod.FromSimple(
                        curPeriod.EmployerName, curPeriod.StartDate, curPeriod.EndDate,
                        basic, basket - delta,
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.Hra),
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.EmployerPf),
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.Gratuity),
                        targetNps,
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.EmployeePf),
                        curPeriod.ProfessionalTaxAnnual,
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.OtherCash),
                        SalaryCalculator.SumComponent(curPeriod, SalaryComponentCode.Superannuation),
                        curPeriod.PfMode, curPeriod.PfRate, curPeriod.GratuityRate, curPeriod.MinWageRatio, curPeriod.IsPreviousEmployer);
                }
            }

            var rentStart = baseTaxYear.StartDate;
            var rentEnd = baseTaxYear.EndDate;
            var evalRents = projectedMonthlyRent > 0m
                ? new List<RentPeriod> { new(rentStart, rentEnd, city, projectedMonthlyRent, LandlordPanAvailable: true) }
                : [];

            var cmp = TaxEngine.Compare(baseInput with
            {
                SalaryPeriods = [evalPeriod],
                RentPeriods = evalRents
            });

            var best = cmp.RecommendedRegime == TaxRegime.New ? cmp.NewRegime : cmp.OldRegime;
            cumulativeTakeHome += best.AnnualTakeHome;
            var takeHomeInc = y == 0 ? 0m : best.AnnualTakeHome - prevTakeHome;
            var takeHomePct = y == 0 || prevTakeHome <= 0m ? 0m : Math.Round((takeHomeInc / prevTakeHome) * 100m, 2);

            var milestones = new List<string>();
            if (y == 0)
            {
                milestones.Add("Baseline");
            }
            else if (prevTax is not null)
            {
                if (cmp.RecommendedRegime != prevTax.RecommendedRegime)
                    milestones.Add($"Flipped → {cmp.RecommendedRegime}");
                if (cmp.OldRegime.SurchargeRate > prevTax.OldRegime.SurchargeRate)
                    milestones.Add(string.Create(IndianFormat.Culture, $"Old {cmp.OldRegime.SurchargeRate:P0} surcharge"));
                if (cmp.NewRegime.SurchargeRate > prevTax.NewRegime.SurchargeRate)
                    milestones.Add(string.Create(IndianFormat.Culture, $"New {cmp.NewRegime.SurchargeRate:P0} surcharge"));
                if (cmp.SalarySummary.EmployerContributionExcess > 0m && prevTax.SalarySummary.EmployerContributionExcess == 0m)
                    milestones.Add("₹7.5L cap hit");
                if (cmp.SharedWarnings.Any(w => w.Code == "WageRuleBreach") && !prevTax.SharedWarnings.Any(w => w.Code == "WageRuleBreach"))
                    milestones.Add("Wages < 50%");
            }

            rows.Add(new YoYProjectionRow(
                YearOffset: y,
                TaxYearLabel: fyLabel,
                AnnualCtc: cmp.SalarySummary.AnnualCtc,
                BaseSalaryGross: cmp.SalarySummary.BaseSalaryGross,
                Basic: cmp.SalarySummary.Basic,
                MonthlyRent: projectedMonthlyRent,
                HraExemption: cmp.OldRegime.HraExemption,
                OldTaxableIncome: cmp.OldRegime.TaxableIncomeRounded,
                NewTaxableIncome: cmp.NewRegime.TaxableIncomeRounded,
                OldTax: cmp.OldRegime.TotalTaxRounded,
                NewTax: cmp.NewRegime.TotalTaxRounded,
                RecommendedRegime: cmp.RecommendedRegime,
                BestTax: best.TotalTaxRounded,
                EffectiveTaxRate: best.EffectiveTaxRate,
                AnnualTakeHome: best.AnnualTakeHome,
                MonthlyTakeHome: best.MonthlyTakeHome,
                CumulativeTakeHome: cumulativeTakeHome,
                YearlyTakeHomeIncrement: takeHomeInc,
                YearlyTakeHomeGrowthPercent: takeHomePct,
                Milestones: milestones));

            prevTax = cmp;
            prevTakeHome = best.AnnualTakeHome;
        }

        return rows;
    }

    private static decimal Pow(decimal value, int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++)
            result *= value;
        return result;
    }
}
