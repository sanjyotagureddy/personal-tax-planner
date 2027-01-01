using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Domain.Tests;

public sealed class MidMonthSwitchTests
{
    [Fact]
    public void SummarizePeriods_ProratesMidMonthEmployerSwitchByCalendarDays()
    {
        var rule = TestRules.Load();
        var oldJob = SalaryPeriod.FromSimple(
            "Employer A", new DateOnly(2026, 4, 1), new DateOnly(2027, 2, 19),
            basic: 1_200_000m, basket: 0m, hra: 600_000m, employerPf: 144_000m, gratuity: 0m,
            isPreviousEmployer: true);
        var newJob = SalaryPeriod.FromSimple(
            "Employer B", new DateOnly(2027, 2, 21), new DateOnly(2027, 3, 31),
            basic: 2_400_000m, basket: 0m, hra: 1_200_000m, employerPf: 288_000m, gratuity: 0m,
            isPreviousEmployer: false);

        var febSegments = SalaryCalculator.GetMonthSegments([oldJob, newJob], 2027, 2);
        Assert.Equal(2, febSegments.Count);
        Assert.Equal(19m / 28m, febSegments.Single(s => s.Period.EmployerName == "Employer A").Weight);
        Assert.Equal(8m / 28m, febSegments.Single(s => s.Period.EmployerName == "Employer B").Weight);

        // Old job: (10 + 19/28) * 100,000 = 1,067,857.14
        // New job: (1 + 8/28) * 200,000 = 257,142.86
        // Total basic = 1,325,000 (not 1,000,000 + 400,000 = 1,400,000!)
        var summary = SalaryCalculator.SummarizePeriods("2026-27", [oldJob, newJob], rule);
        Assert.Equal(1_325_000m, summary.Basic);
    }
}
