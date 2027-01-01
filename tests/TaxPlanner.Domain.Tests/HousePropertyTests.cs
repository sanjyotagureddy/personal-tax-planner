using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;

namespace TaxPlanner.Domain.Tests;

public sealed class HousePropertyTests
{
    [Fact]
    public void RentalOnly_AppliesOwnershipAndPropertyDeductionsWithoutSalaryDeduction()
    {
        var input = new TaxCalculationInput("2026-27", false, [], [], [], 0m, 0m, 0m, TestRules.Load(),
            OtherIncomeEntries: [new OtherIncomeEntry(OtherIncomeType.HouseProperty,
                new DateOnly(2027, 3, 31), 960_000m, 4_000m, "Test property",
                new HousePropertyDetails(60_000m, 100_000m, 50m))]);

        var result = TaxEngine.Compare(input);

        Assert.False(result.ActiveSources.HasSalary);
        Assert.True(result.ActiveSources.HasOtherIncome);
        Assert.Equal(0m, result.OldRegime.StandardDeduction);
        Assert.Equal(265_000m, result.OldRegime.TaxableIncomeRaw);
        Assert.Equal(265_000m, result.NewRegime.TaxableIncomeRaw);
        Assert.Equal(4_000m, result.NewRegime.TdsPaid);
    }

    [Fact]
    public void PropertyLoss_OnlyOldRegimeSetsOffLossAgainstOtherIncomeWithAnnualCap()
    {
        var input = new TaxCalculationInput("2026-27", false, [], [], [], 1_000_000m, 0m, 0m, TestRules.Load(),
            OtherIncomeEntries: [new OtherIncomeEntry(OtherIncomeType.HouseProperty,
                new DateOnly(2027, 3, 31), 100_000m, HouseProperty: new HousePropertyDetails(0m, 500_000m))]);

        var result = TaxEngine.Compare(input);

        Assert.Equal(800_000m, result.OldRegime.TaxableIncomeRaw);
        Assert.Equal(1_000_000m, result.NewRegime.TaxableIncomeRaw);
        Assert.Contains(result.OldRegime.Warnings, w => w.Code == "HousePropertyLossNotSetOff");
    }

    [Theory]
    [InlineData(AgeBracket.Under60, true, 62_500)]
    [InlineData(AgeBracket.Senior60To79, true, 60_000)]
    [InlineData(AgeBracket.SuperSenior80Plus, true, 50_000)]
    [InlineData(AgeBracket.SuperSenior80Plus, false, 62_500)]
    public void OldRegime_UsesResidentAgeBracketForBasicExemption(AgeBracket age, bool resident, decimal expected)
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            "2026-27", false, [], [], [], 750_000m, 0m, 0m, TestRules.Load(),
            IsResident: resident, AgeBracket: age));

        Assert.Equal(expected, result.OldRegime.SlabTax);
    }
}
