using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Income;

public sealed record RentScenarioPoint(
    decimal MonthlyRent,
    string Label,
    decimal HraExemption,
    decimal OldRegimeTax,
    decimal NewRegimeTax,
    decimal SavingsVsNew,
    string LimitingLimb);

public static class HraCalculator
{
    public static bool IsMetroCity(string city, TaxRuleProfile rule) =>
        !string.IsNullOrWhiteSpace(city) &&
        rule.Hra.MetroCities.Any(m => string.Equals(m.Trim(), city.Trim(), StringComparison.OrdinalIgnoreCase));

    public static RentPeriod? FindActiveRentPeriod(IReadOnlyList<RentPeriod> rentPeriods, int year, int month)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return rentPeriods
            .Where(r => r.StartDate <= monthEnd && r.EndDate >= monthStart)
            .OrderByDescending(r => r.StartDate)
            .FirstOrDefault();
    }

    public static (List<HraMonthBreakdown> Months, decimal TotalExemption) CalculateMonthly(
        string taxYear,
        IReadOnlyList<SalaryPeriod> salaryPeriods,
        IReadOnlyList<RentPeriod> rentPeriods,
        TaxRuleProfile rule)
    {
        var months = SalaryCalculator.GetTaxYearMonths(taxYear);
        var breakdowns = new List<HraMonthBreakdown>(12);
        decimal total = 0m;

        for (var i = 0; i < months.Length; i++)
        {
            var (year, month) = months[i];
            var segments = SalaryCalculator.GetMonthSegments(salaryPeriods, year, month);
            var rent = FindActiveRentPeriod(rentPeriods, year, month);

            var eligibleSalary = segments.Sum(s => s.Weight == 1m ? SalaryCalculator.SumEligibleHraSalary(s.Period) / 12m : SalaryCalculator.SumEligibleHraSalary(s.Period) * s.Weight / 12m);
            var hraReceived = segments.Sum(s => s.Weight == 1m ? SalaryCalculator.SumComponent(s.Period, SalaryComponentCode.Hra) / 12m : SalaryCalculator.SumComponent(s.Period, SalaryComponentCode.Hra) * s.Weight / 12m);
            var city = rent?.City ?? string.Empty;
            var isMetro = rent is not null && IsMetroCity(city, rule);
            var rentPaid = rent?.MonthlyRent ?? 0m;

            var limbActual = hraReceived;
            var cityRate = isMetro ? rule.Hra.MetroRate : rule.Hra.NonMetroRate;
            var limbCity = eligibleSalary * cityRate;
            var limbRent = Math.Max(0m, rentPaid - (eligibleSalary * rule.Hra.SalaryPercentThreshold));

            var exemption = rent is null || rentPaid <= 0m || hraReceived <= 0m
                ? 0m
                : Math.Min(limbActual, Math.Min(limbCity, limbRent));

            string limitingLimb;
            if (exemption <= 0m)
                limitingLimb = rent is null || rentPaid <= 0m ? "No rent paid" : "Rent ≤ 10% of salary";
            else if (exemption == limbActual)
                limitingLimb = "Actual HRA received";
            else if (exemption == limbCity)
                limitingLimb = isMetro ? string.Create(IndianFormat.Culture, $"{cityRate:P0} of salary (Metro)") : string.Create(IndianFormat.Culture, $"{cityRate:P0} of salary (Non-metro)");
            else
                limitingLimb = "Rent minus 10% of salary";

            total += exemption;
            breakdowns.Add(new HraMonthBreakdown(
                MonthIndex: i + 1,
                Year: year,
                Month: month,
                City: city,
                IsMetro: isMetro,
                EligibleSalary: RoundingHelper.RoundPaise(eligibleSalary),
                HraReceived: RoundingHelper.RoundPaise(hraReceived),
                RentPaid: RoundingHelper.RoundPaise(rentPaid),
                LimbActualHra: RoundingHelper.RoundPaise(limbActual),
                LimbCityPercent: RoundingHelper.RoundPaise(limbCity),
                LimbRentMinus10: RoundingHelper.RoundPaise(limbRent),
                Exemption: RoundingHelper.RoundPaise(exemption),
                LimitingLimb: limitingLimb));
        }

        return (breakdowns, RoundingHelper.RoundRupee(total));
    }

    public static (decimal MaxAnnualExemption, decimal MonthlyThresholdRent) CalculateThresholdRent(
        string taxYear,
        IReadOnlyList<SalaryPeriod> salaryPeriods,
        string city,
        TaxRuleProfile rule)
    {
        var months = SalaryCalculator.GetTaxYearMonths(taxYear);
        var isMetro = IsMetroCity(city, rule);
        var cityRate = isMetro ? rule.Hra.MetroRate : rule.Hra.NonMetroRate;

        decimal totalEligibleSalary = 0m;
        decimal totalHra = 0m;
        foreach (var (year, month) in months)
        {
            foreach (var (salary, weight) in SalaryCalculator.GetMonthSegments(salaryPeriods, year, month))
            {
                totalEligibleSalary += weight == 1m ? SalaryCalculator.SumEligibleHraSalary(salary) / 12m : SalaryCalculator.SumEligibleHraSalary(salary) * weight / 12m;
                totalHra += weight == 1m ? SalaryCalculator.SumComponent(salary, SalaryComponentCode.Hra) / 12m : SalaryCalculator.SumComponent(salary, SalaryComponentCode.Hra) * weight / 12m;
            }
        }

        var maxExemption = Math.Min(totalHra, totalEligibleSalary * cityRate);
        var annualThresholdRent = maxExemption + (totalEligibleSalary * rule.Hra.SalaryPercentThreshold);
        return (RoundingHelper.RoundRupee(maxExemption), RoundingHelper.RoundRupee(annualThresholdRent / 12m));
    }

    public static List<RentScenarioPoint> BuildRentScenarios(
        TaxCalculationInput baseInput,
        string city,
        decimal currentMonthlyRent,
        decimal? breakEvenMonthlyRent)
    {
        if (baseInput.SalaryPeriods.Count == 0)
            return [];

        var (_, thresholdRent) = CalculateThresholdRent(baseInput.TaxYear, baseInput.SalaryPeriods, city, baseInput.RuleProfile);
        var maxPoint = Math.Max(thresholdRent, Math.Max(currentMonthlyRent, breakEvenMonthlyRent ?? 0m)) + 15_000m;

        var candidateRents = new SortedDictionary<decimal, string>();
        void AddPoint(decimal rent, string label)
        {
            var key = Math.Max(0m, RoundingHelper.RoundRupee(rent));
            if (candidateRents.TryGetValue(key, out var existing))
            {
                if (!existing.Contains(label, StringComparison.OrdinalIgnoreCase))
                    candidateRents[key] = $"{existing} / {label}";
            }
            else
            {
                candidateRents[key] = label;
            }
        }

        AddPoint(0m, "No rent");
        var step = Math.Max(10_000m, RoundingHelper.RoundRupee(thresholdRent / 5m / 5_000m) * 5_000m);
        for (var r = step; r <= maxPoint; r += step)
            AddPoint(r, "Sample");

        if (currentMonthlyRent > 0m) AddPoint(currentMonthlyRent, "Current");
        if (breakEvenMonthlyRent.HasValue && breakEvenMonthlyRent.Value > 0m) AddPoint(breakEvenMonthlyRent.Value, "Break-even");
        if (thresholdRent > 0m) AddPoint(thresholdRent, "Formula Max");

        var months = SalaryCalculator.GetTaxYearMonths(baseInput.TaxYear);
        var start = new DateOnly(months[0].Year, months[0].Month, 1);
        var end = new DateOnly(months[11].Year, months[11].Month, 1).AddMonths(1).AddDays(-1);

        var points = new List<RentScenarioPoint>(candidateRents.Count);
        foreach (var (rent, label) in candidateRents)
        {
            var cmp = TaxEngine.Compare(baseInput with
            {
                RentPeriods = rent > 0m ? [new RentPeriod(start, end, city, rent, LandlordPanAvailable: true)] : []
            });
            var limb = cmp.HraMonthlyBreakdowns.FirstOrDefault()?.LimitingLimb ?? "—";
            points.Add(new RentScenarioPoint(
                MonthlyRent: rent,
                Label: label,
                HraExemption: cmp.OldRegime.HraExemption,
                OldRegimeTax: cmp.OldRegime.TotalTaxRounded,
                NewRegimeTax: cmp.NewRegime.TotalTaxRounded,
                SavingsVsNew: cmp.NewRegime.TotalTaxRounded - cmp.OldRegime.TotalTaxRounded,
                LimitingLimb: limb));
        }

        return points;
    }
}
