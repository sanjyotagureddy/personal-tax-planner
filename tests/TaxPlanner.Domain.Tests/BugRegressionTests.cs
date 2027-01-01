using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tests;

public sealed class BugRegressionTests
{
    private static readonly TaxYear Ty2026 = TaxYear.Parse("2026-27");

    [Theory]
    [InlineData(19_000_000, 2_000_000)]
    [InlineData(19_000_000, 40_000_000)]
    public void Surcharge_SpecialGainsAloneCrossEnhancedThreshold_AllTaxIsCapped(
        decimal ordinaryIncome, decimal gain)
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], ordinaryIncome, 0m, 0m, TestRules.Load(),
            CapitalGainLots: [new(AssetCategory.ListedEquity, "Stock",
                new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 0m, gain)]));

        foreach (var regime in new[] { result.NewRegime, result.OldRegime })
            Assert.Equal((regime.TaxAfterRebate + regime.SpecialRateTax) * 0.15m, regime.Surcharge);
    }

    [Fact]
    public void Surcharge_DividendsAloneCrossEnhancedThreshold_AllTaxIsCapped()
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 19_000_000m, 0m, 0m, TestRules.Load(),
            OtherIncomeEntries: [new(OtherIncomeType.Dividend, new DateOnly(2026, 9, 1), 2_000_000m)]));

        foreach (var regime in new[] { result.NewRegime, result.OldRegime })
            Assert.Equal(regime.TaxAfterRebate * 0.15m, regime.Surcharge);
    }

    [Fact]
    public void SurchargeMarginalRelief_SpecialRateOnly_UsesSpecialRateAtThreshold()
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 0m, 0m, 0m, TestRules.Load(),
            IsResident: false,
            CapitalGainLots: [new(AssetCategory.ListedEquity, "Stock",
                new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 0m, 5_000_100m)]));

        foreach (var regime in new[] { result.NewRegime, result.OldRegime })
        {
            Assert.Equal(99_922m, regime.SurchargeMarginalRelief);
            Assert.Equal(1_040_104m, regime.TotalTaxRaw);
        }
    }

    [Fact]
    public void SurchargeMarginalRelief_MixedIncome_RetainsGainsAtThreshold()
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 4_000_100m, 0m, 0m, TestRules.Load(),
            CapitalGainLots: [new(AssetCategory.ListedEquity, "Stock",
                new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 0m, 1_000_000m)]));

        Assert.Equal(97_933m, result.NewRegime.SurchargeMarginalRelief);
        Assert.Equal(1_019_304m, result.NewRegime.TotalTaxRaw);
    }

    [Fact]
    public void SurchargeMarginalRelief_OrdinaryIncomeCrossesTwoCrore_RetainsSpecialIncome()
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 20_000_100m, 0m, 0m, TestRules.Load(),
            CapitalGainLots: [new(AssetCategory.ListedEquity, "Stock",
                new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 0m, 1_000_000m)]));

        Assert.Equal(557_937.5m, result.NewRegime.SurchargeMarginalRelief);
        Assert.Equal(6_912_984m, result.NewRegime.TotalTaxRaw);
    }

    [Fact]
    public void TakeHome_IncludesActualRealizedGainsAndOneOffIncome_NotTaxableGrandfatheredGain()
    {
        var result = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 200_000m, 0m, 0m, TestRules.Load(),
            CapitalGainLots: [
                new(AssetCategory.ListedEquity, "Grandfathered", new DateOnly(2017, 1, 1),
                    new DateOnly(2026, 9, 1), 100_000m, 1_000_000m, TransferExpenses: 10_000m, FairMarketValue2018: 600_000m),
                new(AssetCategory.ListedEquity, "Loss", new DateOnly(2026, 5, 1),
                    new DateOnly(2026, 9, 1), 100_000m, 50_000m),
                new(AssetCategory.ListedEquity, "Unsold", new DateOnly(2026, 5, 1), null, 100_000m, 2_000_000m)]));

        foreach (var regime in new[] { result.NewRegime, result.OldRegime })
            Assert.Equal(1_040_000m - regime.TotalTaxRounded, regime.AnnualTakeHome);
    }

    [Fact]
    public void OtherLtcgGoldFund_10LakhGain_Adds130000Tax()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple("Co", Ty2026.StartDate, Ty2026.EndDate, 2_075_000m, 0m, 0m, 0m, 0m, professionalTaxAnnual: 0m);
        var goldLtcg = new List<CapitalGainLot>
        {
            // Held > 24 months: ₹10,00,000 LTCG @ 12.5% = ₹1,25,000 + 4% cess = ₹1,30,000
            new(AssetCategory.GoldOrOtherFund, "Gold ETF", new DateOnly(2023, 1, 1), new DateOnly(2026, 6, 1), 500_000m, 1_500_000m),
        };

        var withoutGold = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule, AutoIncludeEmployeePfInSec123: false));
        var withGold = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule, AutoIncludeEmployeePfInSec123: false, CapitalGainLots: goldLtcg));

        Assert.Equal(1_000_000m, withGold.NewRegime.SpecialRateOtherLtcg);
        Assert.Equal(130_000m, withGold.NewRegime.TotalTaxRounded - withoutGold.NewRegime.TotalTaxRounded);
    }

    [Fact]
    public void NonEquityShortTermLoss_IsNotCountedTwice()
    {
        var rule = TestRules.Load();
        var lots = new List<CapitalGainLot>
        {
            // ₹1L short-term gold loss + ₹2L short-term gold gain => net ₹1L gain (NOT ₹0!)
            new(AssetCategory.GoldOrOtherFund, "Gold Loss", new DateOnly(2025, 6, 1), new DateOnly(2026, 6, 1), 300_000m, 200_000m),
            new(AssetCategory.GoldOrOtherFund, "Gold Gain", new DateOnly(2025, 6, 1), new DateOnly(2026, 6, 1), 300_000m, 500_000m),
        };
        var summary = CapitalGainsCalculator.Calculate(lots, 0m, 0m, rule);
        Assert.Equal(100_000m, summary.SlabRateGains);
        Assert.Equal(0m, summary.CarryForwardShortTermLoss);

        // ₹1L short-term gold loss + ₹2L short-term equity gain => net ₹1L equity STCG (NOT ₹0!)
        var crossLots = new List<CapitalGainLot>
        {
            new(AssetCategory.GoldOrOtherFund, "Gold Loss", new DateOnly(2025, 6, 1), new DateOnly(2026, 6, 1), 300_000m, 200_000m),
            new(AssetCategory.ListedEquity, "Equity Gain", new DateOnly(2026, 4, 1), new DateOnly(2026, 9, 1), 100_000m, 300_000m),
        };
        var crossSummary = CapitalGainsCalculator.Calculate(crossLots, 0m, 0m, rule);
        Assert.Equal(0m, crossSummary.SlabRateGains);
        Assert.Equal(100_000m, crossSummary.NetStcgEquity);
        Assert.Equal(0m, crossSummary.CarryForwardShortTermLoss);
    }

    [Fact]
    public void Rebate_TestsEligibilityOnTotalIncome_AppliesToSlabTaxOnly()
    {
        var rule = TestRules.Load();
        // ₹10L slab income + ₹10L STCG => total TI = ₹20L (> ₹12L) => NO rebate!
        // Slab tax on ₹10L = ₹40,000; STCG tax on ₹10L = ₹2,00,000; + 4% cess = ₹2,49,600
        var salary = SalaryPeriod.FromSimple("Co", Ty2026.StartDate, Ty2026.EndDate, 1_075_000m, 0m, 0m, 0m, 0m, professionalTaxAnnual: 0m);
        var stcg = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "Stock", new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 100_000m, 1_100_000m),
        };
        var high = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule, AutoIncludeEmployeePfInSec123: false, CapitalGainLots: stcg));

        Assert.Equal(0m, high.NewRegime.Rebate);
        Assert.Equal(249_600m, high.NewRegime.TotalTaxRounded);

        // ₹8L slab income + ₹4L STCG => total TI = ₹12L (≤ ₹12L) => slab tax ₹20,000 rebated, STCG ₹80,000 + 4% cess = ₹83,200!
        var salary8 = SalaryPeriod.FromSimple("Co", Ty2026.StartDate, Ty2026.EndDate, 875_000m, 0m, 0m, 0m, 0m, professionalTaxAnnual: 0m);
        var stcg4 = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "Stock", new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 100_000m, 500_000m),
        };
        var eligible = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary8], [], [], 0m, 0m, 0m, rule, AutoIncludeEmployeePfInSec123: false, CapitalGainLots: stcg4));

        Assert.Equal(20_000m, eligible.NewRegime.Rebate);
        Assert.Equal(83_200m, eligible.NewRegime.TotalTaxRounded);
    }

    [Fact]
    public void ConsultingTakeHome_UsesActualReceiptsMinusExpensesAndTax()
    {
        var rule = TestRules.Load();
        var receipts = new List<ConsultingReceipt>
        {
            new("Client", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 10), 4_000_000m, 0m, 0m, ReceiptMode.BankTransfer),
        };

        var cmp = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 0m, 0m, 0m, rule, ConsultingReceipts: receipts));

        // Tax on 50% presumptive profit (₹20L) = ₹2,08,000; cash take-home = ₹40L - ₹0 - ₹2,08,000 = ₹37,92,000!
        Assert.Equal(2_000_000m, cmp.NewRegime.ConsultingTaxableIncome);
        Assert.Equal(208_000m, cmp.NewRegime.TotalTaxRounded);
        Assert.Equal(3_792_000m, cmp.NewRegime.AnnualTakeHome);
    }

    [Fact]
    public void AdvanceTax_PresumptiveSingleInstallment_NoInterestBeforeDueDate()
    {
        var rule = TestRules.Load();
        var beforeDue = AdvanceTaxCalculator.Calculate(
            Ty2026.ToString(), 208_000m, 0m, 0m, [], isPresumptiveOnly: true, hasMixedIncomeWithPresumptive: false,
            today: new DateOnly(2026, 12, 31), rule);

        Assert.Equal(0m, beforeDue.EstimatedSec425Interest);
        Assert.Equal(0m, beforeDue.TotalEstimatedInterest);
        Assert.Equal(new DateOnly(2027, 3, 15), beforeDue.NextDueDate);

        var afterDue = AdvanceTaxCalculator.Calculate(
            Ty2026.ToString(), 208_000m, 0m, 0m, [], isPresumptiveOnly: true, hasMixedIncomeWithPresumptive: false,
            today: new DateOnly(2027, 3, 20), rule);

        Assert.Equal(2_080m, afterDue.EstimatedSec425Interest);
    }
}
