using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Income;

public static class SalaryCalculator
{
    public static (int Year, int Month)[] GetTaxYearMonths(string taxYear) => TaxYear.Parse(taxYear).Months;

    public static decimal CalculateAnnualEmployerPf(
        decimal annualBasic,
        PfCalculationMode mode,
        decimal pfRate,
        TaxRuleProfile rule)
    {
        if (mode == PfCalculationMode.StatutoryCeiling)
        {
            var cappedAnnualBasis = Math.Min(annualBasic, rule.Epf.StatutoryMonthlyWageCeiling * 12m);
            return RoundingHelper.RoundRupee(cappedAnnualBasis * pfRate);
        }
        return RoundingHelper.RoundRupee(annualBasic * pfRate);
    }

    public static SalaryPeriod? FindActivePeriod(IReadOnlyList<SalaryPeriod> periods, int year, int month)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return periods
            .Where(p => p.StartDate <= monthEnd && (p.EndDate is null || p.EndDate >= monthStart))
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefault();
    }

    /// <summary>
    /// Splits a month across active salary periods by calendar day (latest StartDate wins on overlap).
    /// Full-month coverage returns a single segment with weight 1.
    /// </summary>
    public static List<(SalaryPeriod Period, decimal Weight)> GetMonthSegments(IReadOnlyList<SalaryPeriod> periods, int year, int month)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = new DateOnly(year, month, daysInMonth);
        var overlapping = periods
            .Where(p => p.StartDate <= monthEnd && (p.EndDate is null || p.EndDate >= monthStart))
            .OrderByDescending(p => p.StartDate)
            .ToList();

        if (overlapping.Count == 0)
            return [];

        if (overlapping[0].StartDate <= monthStart && (overlapping[0].EndDate is null || overlapping[0].EndDate >= monthEnd))
            return [(overlapping[0], 1m)];

        var dayCounts = new Dictionary<SalaryPeriod, int>();
        for (var d = 1; d <= daysInMonth; d++)
        {
            var day = new DateOnly(year, month, d);
            var active = overlapping.FirstOrDefault(p => p.StartDate <= day && (p.EndDate is null || p.EndDate >= day));
            if (active is null)
                continue;
            dayCounts[active] = dayCounts.GetValueOrDefault(active) + 1;
        }

        return [.. dayCounts.Select(kv => (kv.Key, (decimal)kv.Value / daysInMonth))];
    }

    public static decimal SumComponent(SalaryPeriod period, SalaryComponentCode code) =>
        period.Components.Where(c => c.Code == code).Sum(c => c.AnnualAmount);

    public static decimal SumEligibleHraSalary(SalaryPeriod period) =>
        period.Components.Where(c => c.HraBasis).Sum(c => c.AnnualAmount);

    public static SalarySummary SummarizePeriods(
        string taxYear,
        IReadOnlyList<SalaryPeriod> periods,
        TaxRuleProfile rule,
        decimal employerExcessAccretion = 0m)
    {
        var months = GetTaxYearMonths(taxYear);
        var warnings = new List<ValidationWarning>();

        decimal basic = 0m, basket = 0m, hra = 0m, otherCash = 0m;
        decimal employerPf = 0m, gratuity = 0m, employerNps = 0m, superannuation = 0m;
        decimal otherCtc = 0m, employeePf = 0m, professionalTax = 0m;

        decimal activeMonthCount = 0m;
        foreach (var (year, month) in months)
        {
            var segments = GetMonthSegments(periods, year, month);
            if (segments.Count == 0)
                continue;

            foreach (var (period, weight) in segments)
            {
                activeMonthCount += weight;
                decimal Part(decimal annual) => weight == 1m ? annual / 12m : annual * weight / 12m;
                basic += Part(SumComponent(period, SalaryComponentCode.Basic));
                basket += Part(SumComponent(period, SalaryComponentCode.Basket));
                hra += Part(SumComponent(period, SalaryComponentCode.Hra));
                otherCash += Part(SumComponent(period, SalaryComponentCode.OtherCash));
                employerPf += Part(SumComponent(period, SalaryComponentCode.EmployerPf));
                gratuity += Part(SumComponent(period, SalaryComponentCode.Gratuity));
                employerNps += Part(SumComponent(period, SalaryComponentCode.EmployerNps));
                superannuation += Part(SumComponent(period, SalaryComponentCode.Superannuation));
                otherCtc += Part(SumComponent(period, SalaryComponentCode.OtherCtc));
                employeePf += Part(SumComponent(period, SalaryComponentCode.EmployeePf));
                professionalTax += Part(period.ProfessionalTaxAnnual);
            }
        }

        // Clean exact rounding for full-year single-period profiles to avoid 12 * (x/12) drift.
        if (periods.Count == 1 && activeMonthCount == 12m)
        {
            var p = periods[0];
            basic = SumComponent(p, SalaryComponentCode.Basic);
            basket = SumComponent(p, SalaryComponentCode.Basket);
            hra = SumComponent(p, SalaryComponentCode.Hra);
            otherCash = SumComponent(p, SalaryComponentCode.OtherCash);
            employerPf = SumComponent(p, SalaryComponentCode.EmployerPf);
            gratuity = SumComponent(p, SalaryComponentCode.Gratuity);
            employerNps = SumComponent(p, SalaryComponentCode.EmployerNps);
            superannuation = SumComponent(p, SalaryComponentCode.Superannuation);
            otherCtc = SumComponent(p, SalaryComponentCode.OtherCtc);
            employeePf = SumComponent(p, SalaryComponentCode.EmployeePf);
            professionalTax = p.ProfessionalTaxAnnual;
        }
        else
        {
            basic = RoundingHelper.RoundRupee(basic);
            basket = RoundingHelper.RoundRupee(basket);
            hra = RoundingHelper.RoundRupee(hra);
            otherCash = RoundingHelper.RoundRupee(otherCash);
            employerPf = RoundingHelper.RoundRupee(employerPf);
            gratuity = RoundingHelper.RoundRupee(gratuity);
            employerNps = RoundingHelper.RoundRupee(employerNps);
            superannuation = RoundingHelper.RoundRupee(superannuation);
            otherCtc = RoundingHelper.RoundRupee(otherCtc);
            employeePf = RoundingHelper.RoundRupee(employeePf);
            professionalTax = RoundingHelper.RoundRupee(professionalTax);
        }

        var wages = basic + basket;
        var baseSalaryGross = wages + hra + otherCash;
        var remuneration = baseSalaryGross + employerPf;
        var annualCtc = remuneration + gratuity + employerNps + superannuation + otherCtc;

        var minWageRatio = periods.Count > 0
            ? periods.OrderByDescending(p => p.StartDate).First().MinWageRatio
            : rule.WageRule.MinWageShareOfRemuneration;

        var ratioDenominator = remuneration + employerNps + superannuation + otherCtc;
        var wagesRatio = ratioDenominator > 0m ? wages / ratioDenominator : 0m;
        var wagesRatioExclNps = remuneration > 0m ? wages / remuneration : 0m;

        if (ratioDenominator > 0m && wagesRatio < minWageRatio)
        {
            var detail = employerNps > 0m
                ? string.Create(IndianFormat.Culture, $"Wages are {wagesRatio:P2} of remuneration incl. NPS ({wagesRatioExclNps:P2} excl. NPS), below the {minWageRatio:P0} floor.")
                : string.Create(IndianFormat.Culture, $"Wages are {wagesRatio:P2} of remuneration, below the {minWageRatio:P0} floor.");
            warnings.Add(new ValidationWarning(
                "WageRuleBreach",
                WarningSeverity.Warning,
                $"{detail} Warn-only mode: components were NOT auto-adjusted ({rule.WageRule.Citation})."));
        }

        var combinedEmployer = employerPf + employerNps + superannuation;
        var cap = rule.EmployerContributionCap.AnnualLimit;
        var excess = Math.Max(0m, combinedEmployer - cap);
        if (excess > 0m)
        {
            warnings.Add(new ValidationWarning(
                "EmployerContributionCapExceeded",
                WarningSeverity.Warning,
                string.Create(IndianFormat.Culture, $"Combined employer PF + NPS + superannuation (₹{combinedEmployer:N0}) exceeds ₹{cap:N0} by ₹{excess:N0}. Excess is taxable as a perquisite.")));

            if (employerExcessAccretion <= 0m)
            {
                warnings.Add(new ValidationWarning(
                    "EmployerAccretionNotEntered",
                    WarningSeverity.Info,
                    "No annual accretion amount was entered for the excess employer contribution above ₹7,50,000; add accretion details if applicable."));
            }
        }

        var monthlyGross = activeMonthCount > 0 ? baseSalaryGross / activeMonthCount : 0m;

        return new SalarySummary(
            Basic: basic,
            Basket: basket,
            Wages: wages,
            Hra: hra,
            OtherCash: otherCash,
            BaseSalaryGross: baseSalaryGross,
            EmployerPf: employerPf,
            Remuneration: remuneration,
            Gratuity: gratuity,
            EmployerNps: employerNps,
            Superannuation: superannuation,
            OtherCtc: otherCtc,
            EmployeePf: employeePf,
            AnnualCtc: annualCtc,
            WagesToRemunerationRatio: wagesRatio,
            CombinedEmployerRetirementContributions: combinedEmployer,
            EmployerContributionExcess: excess,
            ProfessionalTaxAnnual: professionalTax,
            MonthlyGross: RoundingHelper.RoundPaise(monthlyGross),
            Warnings: warnings);
    }
}
