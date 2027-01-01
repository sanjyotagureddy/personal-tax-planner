using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tests;

public sealed class MultiIncomeTests
{
    private static readonly TaxYear Ty2026 = TaxYear.Parse("2026-27");

    [Fact]
    public void ConsultingCalculator_PresumptiveSec58_Uses50PercentAndHigherOverride()
    {
        var rule = TestRules.Load();
        var receipts = new List<ConsultingReceipt>
        {
            new("Acme", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 10), 2_000_000m, 360_000m, 200_000m, ReceiptMode.BankTransfer),
            new("Globex", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 12), 4_000_000m, 0m, 0m, ReceiptMode.WireExport, GstSupplyType.ExportZeroRated),
        };

        var res = ConsultingCalculator.Calculate(Ty2026.ToString(), receipts, [], new ConsultingSettings(), rule);

        Assert.Equal(6_000_000m, res.GrossReceipts); // GST excluded
        Assert.Equal(360_000m, res.TotalGstCollected);
        Assert.Equal(200_000m, res.TotalTdsDeducted);
        Assert.True(res.IsEnhancedLimitApplicable); // 0% cash <= 5%
        Assert.Equal(7_500_000m, res.ApplicablePresumptiveLimit);
        Assert.True(res.IsPresumptiveEligible);
        Assert.Equal(3_000_000m, res.PresumptiveDeemedProfit);
        Assert.Equal(3_000_000m, res.TaxableProfitUsed);
        Assert.False(res.BooksAndAuditRequired);
        Assert.Contains(res.Warnings, w => w.Code == "PresumptiveLimitApproaching"); // 60L = 80% of 75L
        Assert.Contains(res.Warnings, w => w.Code == "GstRegistrationRequired"); // 60L > 20L
        Assert.Contains(res.Warnings, w => w.Code == "GstExportOfServices");
        Assert.Contains(res.Warnings, w => w.Code == "BusinessRegimeSwitchWarning");
        Assert.Contains(res.Warnings, w => w.Code == "ConsultingGstExclusionNote");

        // Higher override is honored
        var higher = ConsultingCalculator.Calculate(Ty2026.ToString(), receipts, [], new ConsultingSettings(DeclaredProfitOverride: 3_600_000m), rule);
        Assert.Equal(3_600_000m, higher.TaxableProfitUsed);
        Assert.False(higher.BooksAndAuditRequired);

        // Lower override still floors at 50% in presumptive mode and flags books & audit
        var lower = ConsultingCalculator.Calculate(Ty2026.ToString(), receipts, [], new ConsultingSettings(DeclaredProfitOverride: 2_000_000m), rule);
        Assert.Equal(3_000_000m, lower.TaxableProfitUsed);
        Assert.True(lower.BooksAndAuditRequired);
        Assert.Contains(lower.Warnings, w => w.Code == "BooksAndAuditRequired");
    }

    [Fact]
    public void ConsultingCalculator_CashAbove5Percent_DropsLimitTo50LAndBlocksOverLimit()
    {
        var rule = TestRules.Load();
        var receipts = new List<ConsultingReceipt>
        {
            new("Client A", new DateOnly(2026, 6, 1), null, 5_000_000m, 0m, 0m, ReceiptMode.BankTransfer),
            new("Client B", new DateOnly(2026, 8, 1), null, 400_000m, 0m, 0m, ReceiptMode.Cash), // ~7.4% cash > 5%
        };
        var expenses = new List<ConsultingExpense>
        {
            new("Rent", new DateOnly(2026, 7, 1), 600_000m),
            new("Laptop", new DateOnly(2026, 7, 15), 100_000m, IsDepreciation: true),
        };

        var res = ConsultingCalculator.Calculate(Ty2026.ToString(), receipts, expenses, new ConsultingSettings(ConsultingMethod.PresumptiveSec58), rule);

        Assert.False(res.IsEnhancedLimitApplicable);
        Assert.Equal(5_000_000m, res.ApplicablePresumptiveLimit);
        Assert.False(res.IsPresumptiveEligible);
        Assert.Equal(ConsultingMethod.ActualExpenses, res.SelectedMethod);
        Assert.Equal(4_700_000m, res.ActualProfitTaxable); // 54L - 6L - 1L
        Assert.Equal(4_700_000m, res.TaxableProfitUsed);
        Assert.True(res.BooksAndAuditRequired);
        Assert.Contains(res.Warnings, w => w.Code == "PresumptiveLimitExceeded" && w.Severity == WarningSeverity.Error);
    }

    [Fact]
    public void ConsultingCalculator_GstDueDates_MonthlyVsQrmp()
    {
        var rule = TestRules.Load();
        var monthly = ConsultingCalculator.Calculate(Ty2026.ToString(), [], [], new ConsultingSettings(IsQrmpFiler: false), rule);
        var qrmp = ConsultingCalculator.Calculate(Ty2026.ToString(), [], [], new ConsultingSettings(IsQrmpFiler: true), rule);

        Assert.Equal(24, monthly.UpcomingGstDueDates.Count); // 12 months * (GSTR-1 + GSTR-3B)
        Assert.Equal(8, qrmp.UpcomingGstDueDates.Count); // 4 quarters * (GSTR-1 + GSTR-3B)
        Assert.Contains(monthly.UpcomingGstDueDates, d => d.ReturnName == "GSTR-1" && d.DueDate == new DateOnly(2026, 5, 11));
        Assert.Contains(qrmp.UpcomingGstDueDates, d => d.ReturnName == "GSTR-3B (QRMP)" && d.DueDate == new DateOnly(2026, 7, 22));
    }

    [Fact]
    public void TaxEngine_NewRegimeRebate_AppliesToSlabTaxOnly_NotSpecialRateEquityGains()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple(
            "Tech Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 1_075_000m, basket: 0m, hra: 0m, employerPf: 0m, gratuity: 0m, professionalTaxAnnual: 0m);
        var lots = new List<CapitalGainLot>
        {
            // STCG equity: 1,00,000 gain @ 20% = 20,000 + 4% cess = 20,800 (NOT rebated by Sec. 156)
            new(AssetCategory.ListedEquity, "XYZ", new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 100_000m, 200_000m),
        };

        var input = new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, CapitalGainLots: lots);

        var cmp = TaxEngine.Compare(input);

        // Slab TI = 10,00,000 <= 12,00,000 => slab tax rebated to 0; STCG tax of 20,000 + 4% cess = 20,800 remains!
        Assert.Equal(0m, cmp.NewRegime.TaxAfterRebate);
        Assert.Equal(20_000m, cmp.NewRegime.SpecialRateTax);
        Assert.Equal(20_800m, cmp.NewRegime.TotalTaxRounded);
        Assert.True(cmp.ActiveSources.HasSalary && cmp.ActiveSources.HasCapitalGains);
    }

    [Fact]
    public void TaxEngine_ResidentUnusedBasicExemption_OffsetsEquityGains()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple(
            "Part Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 275_000m, basket: 0m, hra: 0m, employerPf: 0m, gratuity: 0m, professionalTaxAnnual: 0m); // Slab TI = 2,00,000
        var lots = new List<CapitalGainLot>
        {
            // STCG equity: 3,00,000; unused New basic exemption = 4,00,000 - 2,00,000 = 2,00,000 => taxable STCG = 1,00,000
            new(AssetCategory.ListedEquity, "ABC", new DateOnly(2026, 5, 1), new DateOnly(2026, 10, 1), 100_000m, 400_000m),
        };

        var resident = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, CapitalGainLots: lots, IsResident: true));
        var nonResident = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, CapitalGainLots: lots, IsResident: false));

        Assert.Equal(200_000m, resident.NewRegime.BasicExemptionUsedOnSpecialGains);
        Assert.Equal(100_000m, resident.NewRegime.SpecialRateStcgEquity);
        Assert.Equal(20_800m, resident.NewRegime.TotalTaxRounded);

        Assert.Equal(0m, nonResident.NewRegime.BasicExemptionUsedOnSpecialGains);
        Assert.Equal(300_000m, nonResident.NewRegime.SpecialRateStcgEquity);
        Assert.Equal(62_400m, nonResident.NewRegime.TotalTaxRounded);
    }

    [Fact]
    public void TaxEngine_CapitalLossSetOff_StclOffsetsBoth_LtclOffsetsLtcgOnly()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple(
            "Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 2_075_000m, basket: 0m, hra: 0m, employerPf: 0m, gratuity: 0m, professionalTaxAnnual: 0m);
        var lots = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "STGain", new DateOnly(2026, 5, 1), new DateOnly(2026, 8, 1), 100_000m, 200_000m), // +1L STCG
            new(AssetCategory.ListedEquity, "LTGain", new DateOnly(2024, 1, 1), new DateOnly(2026, 8, 1), 100_000m, 500_000m), // +4L LTCG
        };

        // BF LTCL = 1.5L reduces LTCG 4L -> 2.5L (does NOT touch STCG 1L); after 1.25L exempt => 1.25L taxable LTCG
        var cmp = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, CapitalGainLots: lots, BroughtForwardLongTermLoss: 150_000m));

        Assert.Equal(100_000m, cmp.NewRegime.SpecialRateStcgEquity);
        Assert.Equal(125_000m, cmp.NewRegime.SpecialRateLtcgEquity);
    }

    [Fact]
    public void TaxEngine_SurchargeCap15Percent_AppliesToDividendAndEquityGains()
    {
        var rule = TestRules.Load();
        var salary = SalaryPeriod.FromSimple(
            "Exec Co", Ty2026.StartDate, Ty2026.EndDate,
            basic: 25_075_000m, basket: 0m, hra: 0m, employerPf: 0m, gratuity: 0m, professionalTaxAnnual: 0m); // Slab TI = 2.5Cr (25% tier)
        var lots = new List<CapitalGainLot>
        {
            new(AssetCategory.ListedEquity, "Eq", new DateOnly(2026, 5, 1), new DateOnly(2026, 9, 1), 0m, 1_000_000m), // 10L STCG
        };

        var cmp = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [salary], [], [], 0m, 0m, 0m, rule,
            AutoIncludeEmployeePfInSec123: false, CapitalGainLots: lots));

        var uncapped = cmp.NewRegime.TaxAfterRebate * 0.25m + cmp.NewRegime.SpecialRateTax * 0.25m;
        var expected = cmp.NewRegime.TaxAfterRebate * 0.25m + cmp.NewRegime.SpecialRateTax * 0.15m;
        Assert.Equal(expected, cmp.NewRegime.Surcharge);
        Assert.True(cmp.NewRegime.Surcharge < uncapped);
    }

    [Fact]
    public void TaxEngine_ConsultingTdsAndOtherIncomeTds_AreCreditedInTdsGap()
    {
        var rule = TestRules.Load();
        var receipts = new List<ConsultingReceipt>
        {
            new("Acme", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 10), 2_000_000m, 0m, 200_000m, ReceiptMode.BankTransfer),
        };
        var other = new List<OtherIncomeEntry>
        {
            new(OtherIncomeType.FdInterest, new DateOnly(2026, 6, 1), 50_000m, 5_000m, "HDFC FD"),
        };

        var cmp = TaxEngine.Compare(new TaxCalculationInput(
            Ty2026.ToString(), false, [], [], [], 0m, 10_000m, 0m, rule,
            ConsultingReceipts: receipts, OtherIncomeEntries: other));

        Assert.Equal(215_000m, cmp.NewRegime.TdsPaid); // 10k manual + 200k consulting + 5k FD
        Assert.Equal(cmp.NewRegime.TotalTaxRounded - 215_000m, cmp.NewRegime.TdsGap);
        Assert.Equal("Consulting + Other Income", cmp.ActiveSources.BadgeLabel);
    }
}
