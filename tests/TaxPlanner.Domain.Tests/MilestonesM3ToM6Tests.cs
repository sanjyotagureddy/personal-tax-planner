using TaxPlanner.Domain;
using TaxPlanner.Domain.Reconciliation;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tests;

public sealed class MilestonesM3ToM6Tests
{
    private static readonly TaxYear Ty2026 = TaxYear.Parse("2026-27");

    [Fact]
    public void CapitalGains_GrandfatheringFifoAndCsvDedup_WorkAccurately()
    {
        var rule = TestRules.Load();
        var buys = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "TCS", new DateOnly(2017, 1, 1), null, 100_000m, 0m, FairMarketValue2018: 150_000m, Units: 100m),
            new(AssetCategory.ListedEquity, "TCS", new DateOnly(2025, 1, 1), null, 200_000m, 0m, Units: 100m),
        };

        var matched = CapitalGainsCalculator.MatchFifo(buys, "TCS", new DateOnly(2026, 9, 1), 120m, 2_000m);
        Assert.Equal(2, matched.Count);
        Assert.Equal(100m, matched[0].Units); // oldest lot first
        Assert.Equal(20m, matched[1].Units);

        var summary = CapitalGainsCalculator.Calculate(matched, 0m, 0m, rule);
        // First lot: FMV 2018 = 150,000, Sale = 200,000 => gain = 50,000 (not 100,000!)
        // Second lot: Cost = 40,000, Sale = 40,000 => gain = 0
        Assert.Equal(50_000m, summary.GrossLtcgEquity);
        Assert.Equal(50_000m, summary.LtcgExemptionApplied);
        Assert.Equal(0m, summary.TaxableLtcgEquity);

        var csv = """
            AssetCategory,SecurityName,BuyDate,SellDate,BuyCost,SaleValue,Fmv2018,Expenses,Units,Note
            ListedEquity,TCS,2017-01-01,2026-09-01,100000,200000,150000,0,100,dup
            ListedEquity,INFY,2026-04-10,2026-08-10,50000,60000,,100,10,new
            """;
        var imported = CapitalGainsCalculator.ImportCsv(csv, matched);
        Assert.Single(imported.Imported);
        Assert.Equal(1, imported.DuplicateCount);
        Assert.Empty(imported.Errors);
    }

    [Fact]
    public void CapitalGains_DebtPost2023_GoesToSlab_AndLossCarriesForward8Years()
    {
        var rule = TestRules.Load();
        var lots = new List<CapitalGainLot>
        {
            new(AssetCategory.DebtMutualFund, "Liquid Fund", new DateOnly(2024, 5, 1), new DateOnly(2026, 6, 1), 100_000m, 120_000m),
            new(AssetCategory.ListedEquity, "Loss Stock", new DateOnly(2024, 1, 1), new DateOnly(2026, 6, 1), 200_000m, 100_000m),
        };

        var summary = CapitalGainsCalculator.Calculate(lots, 30_000m, 0m, rule);
        // BF STCL ₹30,000 offsets the ₹20,000 deemed STCG from the post-2023 debt fund, leaving ₹10,000 STCL to carry forward.
        Assert.Equal(0m, summary.SlabRateGains);
        Assert.Equal(10_000m, summary.CarryForwardShortTermLoss);
        Assert.Equal(100_000m, summary.CarryForwardLongTermLoss);
        Assert.Equal(8, summary.CarryForwardYears);
    }

    [Fact]
    public void TaxEngine_SavingsInterestDeduction_AppliesUpTo10kInOldRegimeOnly()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple("Co", Ty2026.StartDate, Ty2026.EndDate, 1_500_000m, 0m, 0m, 0m, 0m, professionalTaxAnnual: 0m);
        var entries = new List<OtherIncomeEntry>
        {
            new(OtherIncomeType.SavingsInterest, new DateOnly(2026, 9, 30), 18_000m),
        };

        var cmp = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, OtherIncomeEntries: entries));

        Assert.Equal(0m, cmp.NewRegime.TotalDeductions);
        Assert.Equal(10_000m, cmp.OldRegime.TotalDeductions);
    }

    [Fact]
    public void AdvanceTax_ThresholdSchedulePresumptiveAndInterest()
    {
        var rule = TestRules.Load();

        // Below ₹10k net liability => not required
        var below = AdvanceTaxCalculator.Calculate(Ty2026.ToString(), 50_000m, 42_000m, 0m, [], false, false, new DateOnly(2026, 10, 1), rule);
        Assert.False(below.IsAdvanceTaxRequired);
        Assert.Equal(0m, below.TotalEstimatedInterest);

        // Regular quarterly schedule with missed Q1/Q2
        var regular = AdvanceTaxCalculator.Calculate(
            Ty2026.ToString(), 200_000m, 50_000m, 50_000m, [], false, false,
            new DateOnly(2026, 10, 1), rule, lateFilingMonths: 1, sec424Months: 2);
        Assert.True(regular.IsAdvanceTaxRequired);
        Assert.Equal(100_000m, regular.NetAdvanceTaxLiability);
        Assert.Equal(4, regular.Schedule.Count);
        Assert.Equal(15_000m, regular.Schedule[0].CumulativeTarget);
        Assert.Equal(45_000m, regular.Schedule[1].CumulativeTarget);
        Assert.True(regular.EstimatedSec425Interest > 0m);
        Assert.True(regular.EstimatedSec424Interest > 0m);
        Assert.True(regular.EstimatedSec423Interest > 0m);

        // Presumptive-only single 15 March installment
        var pres = AdvanceTaxCalculator.Calculate(
            Ty2026.ToString(), 100_000m, 0m, 0m, [], isPresumptiveOnly: true, hasMixedIncomeWithPresumptive: false,
            new DateOnly(2026, 10, 1), rule);
        Assert.Single(pres.Schedule);
        Assert.Equal(new DateOnly(2027, 3, 15), pres.Schedule[0].DueDate);
    }

    [Fact]
    public void AdvanceTax_ProjectedSalaryTdsReducesBalanceWithoutIncreasingCreditedTds()
    {
        var rule = TestRules.Load();

        var summary = AdvanceTaxCalculator.Calculate(
            Ty2026.ToString(), 798_890m, 549_850m, 184_978.64m, [], false, false,
            new DateOnly(2027, 1, 1), rule);

        Assert.Equal(549_850m, summary.TotalTdsCredited);
        Assert.Equal(184_978.64m, summary.ExpectedSalaryTds);
        Assert.Equal(64_061.36m, summary.NetAdvanceTaxLiability);
        Assert.Equal(64_061.36m, summary.BalanceRemaining);
    }

    [Fact]
    public void OptimisationEngine_GeneratesCrossIncomeIdeasAndComparator()
    {
        var rule = TestRules.Load();
        var receipts = new List<ConsultingReceipt>
        {
            new("Acme", new DateOnly(2026, 5, 1), null, 4_000_000m, 0m, 0m, ReceiptMode.BankTransfer),
        };
        var expenses = new List<ConsultingExpense>
        {
            new("Office", new DateOnly(2026, 6, 1), 2_500_000m),
        };
        var lots = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "Loss Lot", new DateOnly(2025, 1, 1), null, 200_000m, 150_000m),
        };
        var input = new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 0m, 0m, 0m, rule,
            ConsultingReceipts: receipts, ConsultingExpenses: expenses, CapitalGainLots: lots);
        var cmp = TaxEngine.Compare(input);
        var ideas = OptimisationEngine.Generate(input, cmp);

        Assert.Contains(ideas, i => i.Key == "consulting-method" && i.TaxSaved > 0m);
        Assert.Contains(ideas, i => i.Key == "ltcg-harvest" && i.TaxSaved > 0m);
        Assert.Contains(ideas, i => i.Key == "loss-harvest" && i.TaxSaved > 0m);

        var vs = OptimisationEngine.CompareSalaryVsConsulting(Ty2026.ToString(), 5_000_000m, 5_000_000m, 35_000m, rule);
        Assert.True(vs.SalariedTax > 0m);
        Assert.True(vs.ConsultingTax > 0m);
    }

    [Fact]
    public void ReconciliationEngine_DetectsMismatches()
    {
        var app = new StatementTotals(5_000_000m, 1_000_000m, 10_000m, 25_000m, 300_000m, 800_000m);
        var ais = new StatementTotals(5_000_000m, 1_000_000m, 12_000m, 25_000m, 300_000m, 790_000m);
        var report = ReconciliationEngine.Compare(app, ais);

        Assert.True(report.HasAnyMismatch);
        Assert.Equal(2, report.Lines.Count(l => l.HasMismatch));
        Assert.Contains(report.Lines, l => l.Field == "Dividends" && l.Difference == -2_000m);
        Assert.Contains(report.Lines, l => l.Field == "Total TDS Credited" && l.Difference == 10_000m);
    }
}
