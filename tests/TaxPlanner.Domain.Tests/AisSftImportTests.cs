using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Domain.Tests;

public sealed class AisSftImportTests
{
    private static readonly TaxRuleProfile Rule = TestRules.Load();

    [Fact]
    public void ImportCsv_AisSft_ParsesQuotedAmountsClassifiesLotsAndSkipsDuplicates()
    {
        const string csv = "\uFEFFL2 level information (Same in all rows),,,,,,,Relevant L1 level information\r\n"
            + "S.No,Information Category,Information Code,Information Description,Information Source,Amount Description,Amount,AMC Name (Code),Date of Sale/Transfer,Security Class,Security Name (Security Code),Debit Type,Credit Type,Asset Type,Quantity,Sale Price Per unit,Sales Consideration - Reported by Source,Sales Consideration - Modified,STT,Cost of Acquisition,Unit FMV,Fair Market Value,Indexed Cost of Acquisition,Status,Feedback,\r\n"
            + "1, Sale of securities and units of mutual fund,SFT-2518-OTU(M),Sale of other unit (RTA),RTA (SYNTHETIC),Value of consideration,\"10,000\",\"SAMPLE MF(100)\",\"21-APR-2026\",\"Other Units\",\"SAMPLE SILVER FOF_Growth(INF000A01)\",\"AMC (redemption)\",\"AMC (purchase)\",\"Short term\",\"35.89\",\"41.73\",\"1,498\",\"\",\"0\",\"2,009\",\"0\",\"0\",\"0\",\"Active\",\"Optional\"\r\n"
            + "2, Sale of securities and units of mutual fund,SFT-2518-OTU(M),Sale of other unit (RTA),RTA (SYNTHETIC),Value of consideration,\"10,000\",\"SAMPLE MF(100)\",\"01-APR-2026\",\"Other Units\",\"SAMPLE MULTI ASSET FUND_Growth(INF000A02)\",\"AMC (redemption)\",\"AMC (purchase)\",\"Short term\",\"101.19\",\"22.83\",\"2,310\",\"2,500\",\"0\",\"2,522\",\"0\",\"0\",\"0\",\"Active\",\"Optional\"\r\n"
            + "3, Sale of securities and units of mutual fund,SFT-2518-OTU(M),Sale of other unit (RTA),RTA (SYNTHETIC),Value of consideration,\"10,000\",\"SAMPLE MF(100)\",\"15-MAY-2026\",\"Other Units\",\"SAMPLE LIQUID DEBT FUND(INF000A03)\",\"AMC (redemption)\",\"AMC (purchase)\",\"Long term\",\"10.00\",\"120.00\",\"1,200\",\"\",\"0\",\"1,000\",\"0\",\"0\",\"0\",\"Active\",\"Optional\"\r\n"
            + "4, Sale of securities and units of mutual fund,SFT-2517-EQU(M),Sale of equity unit (RTA),RTA (SYNTHETIC),Value of consideration,\"10,000\",\"SAMPLE MF(100)\",\"10-JUN-2026\",\"Equity\",\"SAMPLE NIFTY INDEX FUND(INF000A04)\",\"AMC (redemption)\",\"AMC (purchase)\",\"Long term\",\"50.00\",\"100.00\",\"5,000\",\"\",\"5\",\"3,000\",\"50\",\"2,500\",\"0\",\"Active\",\"Optional\"\r\n"
            + "5, Sale of securities and units of mutual fund,SFT-2518-OTU(M),Sale of other unit (RTA),RTA (SYNTHETIC),Value of consideration,\"10,000\",\"SAMPLE MF(100)\",\"21-APR-2026\",\"Other Units\",\"INACTIVE ROW FUND\",\"AMC (redemption)\",\"AMC (purchase)\",\"Short term\",\"10\",\"10\",\"100\",\"\",\"0\",\"90\",\"0\",\"0\",\"0\",\"Inactive\",\"Optional\"\r\n"
            + "6, Interest from savings account,SFT-2516-INT,Interest,BANK,Interest,\"500\",\"\",\"31-MAR-2027\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"500\",\"\",\"0\",\"0\",\"0\",\"0\",\"0\",\"Active\",\"Optional\"\r\n";

        var first = CapitalGainsCalculator.ImportCsv(csv, []);

        Assert.Equal("AIS SFT CSV", first.DetectedFormat);
        Assert.Equal("2026-27", first.StatementTaxYear);
        Assert.Empty(first.Errors);
        Assert.Equal(4, first.Imported.Count);
        Assert.Equal(0, first.DuplicateCount);
        Assert.Equal(5m, first.ReportedStt);
        Assert.NotNull(first.Warnings);
        Assert.Contains(first.Warnings!, w => w.Contains("buy date", StringComparison.OrdinalIgnoreCase) || w.Contains("purchase date", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(first.Warnings!, w => w.Contains("non-Active", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(first.Warnings!, w => w.Contains("non-capital-gain", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(first.Warnings!, w => w.Contains("Multi-Asset", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(first.Warnings!, w => w.Contains("STT", StringComparison.OrdinalIgnoreCase));

        // Lot 1: Silver FoF STCG -> GoldOrOtherFund, Sale=1498, Cost=2009
        var silver = first.Imported[0];
        Assert.Equal(AssetCategory.GoldOrOtherFund, silver.AssetCategory);
        Assert.Equal(new DateOnly(2026, 4, 21), silver.SellDate);
        Assert.Equal(1498m, silver.SaleValue);
        Assert.Equal(2009m, silver.BuyCost);
        Assert.Equal(35.89m, silver.Units);

        // Lot 2: Modified sales consideration (2500) overrides reported (2310)
        var multiAsset = first.Imported[1];
        Assert.Equal(AssetCategory.GoldOrOtherFund, multiAsset.AssetCategory);
        Assert.Equal(2500m, multiAsset.SaleValue);
        Assert.Equal(2522m, multiAsset.BuyCost);

        // Lot 3: Plain debt Long Term -> DebtMutualFund with BuyDate >24 mo earlier
        var debt = first.Imported[2];
        Assert.Equal(AssetCategory.DebtMutualFund, debt.AssetCategory);
        Assert.True(debt.SellDate!.Value > debt.BuyDate.AddMonths(24));

        // Lot 4: Equity MF Long Term -> EquityMutualFund with BuyDate >12 mo earlier and FMV preserved
        var equity = first.Imported[3];
        Assert.Equal(AssetCategory.EquityMutualFund, equity.AssetCategory);
        Assert.True(equity.SellDate!.Value > equity.BuyDate.AddMonths(12));
        Assert.Equal(2500m, equity.FairMarketValue2018);

        // Verify downstream tax classification matches AIS short/long-term flags
        // STCL = (2009 - 1498) + (2522 - 2500) = 533; offsets Other LTCG (200) then Equity LTCG (2000) -> 1667 net Equity LTCG, 0 carry-forward
        var summary = CapitalGainsCalculator.Calculate(first.Imported, 0m, 0m, Rule);
        Assert.Equal(2000m, summary.GrossLtcgEquity);
        Assert.Equal(0m, summary.OtherLtcgGains);
        Assert.Equal(1667m, summary.NetLtcgEquityBeforeExemption);
        Assert.Equal(0m, summary.CarryForwardShortTermLoss);

        // Re-import skips duplicates
        var second = CapitalGainsCalculator.ImportCsv(csv, first.Imported);
        Assert.Empty(second.Imported);
        Assert.Equal(4, second.DuplicateCount);
        Assert.Empty(second.Errors);
    }

    [Fact]
    public void ImportCsv_AisSftPurchaseSummary_IsAcknowledgedWithoutErrorsOrDoubleCounting()
    {
        const string purchaseCsv = "\uFEFFL2 level information (Same in all rows),,,,,,,Relevant L1 level information\r\n"
            + "S.No,Information Category,Information Code,Information Description,Information Source,Amount Description,Amount,Quarter,Client ID,AMC Name (Code),Holder Flag,Total Purchase Amount - Reported by Source,Total Purchase Amount - Modified,Total Sales Value,Status,Feedback,\r\n"
            + "1, Purchase of securities and units of mutual funds,SFT-2518(Pur),Purchase of mutual funds (SFT - 2518),RTA (SYNTHETIC),Total purchase amount,\"63,907\",\"Q1(Apr-Jun)\",\"0000000000\",\"SAMPLE MF\",\"First\",\"63,907\",\"\",\"63,361\",\"Active\",\"Optional\"\r\n";

        var result = CapitalGainsCalculator.ImportCsv(purchaseCsv, []);

        Assert.Equal("AIS SFT Purchase Summary", result.DetectedFormat);
        Assert.Empty(result.Imported);
        Assert.Empty(result.Errors);
        Assert.NotNull(result.Warnings);
        Assert.Contains(result.Warnings!, w => w.Contains("63,907", StringComparison.Ordinal) && w.Contains("NOT taxable", StringComparison.OrdinalIgnoreCase));
    }
}
