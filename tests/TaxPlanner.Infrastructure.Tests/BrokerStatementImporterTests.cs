using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using TaxPlanner.Domain;
using TaxPlanner.Infrastructure.StatementImports;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class BrokerStatementImporterTests
{
    private readonly BrokerStatementImporter _importer = new();

    [Fact]
    public void ImportXlsx_UpstoxEquities_ParsesLotsChargesAndDetectsDuplicates()
    {
        using var stream = BuildXlsx(new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>
        {
            ["Equities"] =
            [
                ["Name", "Synthetic User"],
                ["PAN", "ABCDE1234F"],
                ["Financial Year", "2526"],
                ["Charges"],
                ["Description", "Amount"],
                ["Brokerage", "100.00"],
                ["Exchange Transaction Charges", "24.44"],
                ["SECURITIES TRANSACTION TAX", "7.00"],
                ["TOTAL", "131.44"],
                ["Scrip Name", "Symbol", "Qty", "Buy Date", "Buy Amt", "Sell Date", "Sell Amt"],
                ["Sample Tech Ltd", "SMPLTECH", "10", "15-01-2025", "₹10,000.00", "20-06-2025", "₹12,500.50"],
                ["Alpha Corp", "ALPHA", "5", "01-03-2024", "₹5,000.00", "10-08-2025", "₹7,200.00"],
                ["TOTAL", "", "", "", "15000.00", "", "19700.50"],
            ],
        }, useSharedStrings: true);

        var first = _importer.ImportXlsx(stream, []);

        Assert.Equal("Upstox Equities", first.DetectedFormat);
        Assert.Equal("2025-26", first.StatementTaxYear);
        Assert.Empty(first.Errors);
        Assert.Equal(2, first.Imported.Count);
        Assert.Equal(0, first.DuplicateCount);
        Assert.Equal(124.44m, first.ReportedNonSttCharges);
        Assert.Equal(7.00m, first.ReportedStt);
        Assert.Contains(first.Warnings, w => w.Contains("non-STT", StringComparison.OrdinalIgnoreCase) && w.Contains("124.44", StringComparison.Ordinal));
        Assert.Contains(first.Warnings, w => w.Contains("STT", StringComparison.OrdinalIgnoreCase) && w.Contains("7.00", StringComparison.Ordinal));

        var lot1 = first.Imported[0];
        Assert.Equal(AssetCategory.ListedEquity, lot1.AssetCategory);
        Assert.Equal("SMPLTECH", lot1.SecurityName);
        Assert.Equal(new DateOnly(2025, 1, 15), lot1.BuyDate);
        Assert.Equal(new DateOnly(2025, 6, 20), lot1.SellDate);
        Assert.Equal(10_000.00m, lot1.BuyCost);
        Assert.Equal(12_500.50m, lot1.SaleValue);
        Assert.Equal(10m, lot1.Units);

        // Re-importing against existing lots should skip all duplicates.
        stream.Position = 0;
        var second = _importer.ImportXlsx(stream, first.Imported);
        Assert.Empty(second.Imported);
        Assert.Equal(2, second.DuplicateCount);
        Assert.Empty(second.Errors);
    }

    [Fact]
    public void ImportXlsx_FundsIndiaMf_MapsCategoriesGrandfatheringAndWarnsOnFoFs()
    {
        using var stream = BuildXlsx(new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>
        {
            ["Transaction Level"] =
            [
                ["Period", "01-Apr-2025 to 31-Mar-2026"],
                ["Account Name", "Scheme Name", "Asset Type", "Purchase Date", "Sale Date", "Units", "Purchase Value", "Sale Value", "Grandfathered NAV", "STT", "Units"],
                ["Holder A", "Sample Equity Growth Fund", "Equity", "10-May-2017", "15-May-2025", "100", "10000", "25000", "125.50", "25.00", "999"],
                ["Holder A", "Sample Gold ETF FoF", "Debt", "01-Jun-2024", "10-Nov-2025", "50", "50000", "65000", "0", "0", "50"],
                ["Holder A", "Sample Liquid Debt Fund", "Debt", "05-Jan-2024", "15-Jul-2025", "200", "20000", "21800", "0", "0", "200"],
                ["FIFO Rule", "For the purpose of tax calculation..."],
            ],
        }, useSharedStrings: false);

        var first = _importer.ImportXlsx(stream, []);

        Assert.Equal("FundsIndia MF", first.DetectedFormat);
        Assert.Equal("2025-26", first.StatementTaxYear);
        Assert.Empty(first.Errors);
        Assert.Equal(3, first.Imported.Count);
        Assert.Equal(0, first.DuplicateCount);
        Assert.Equal(25.00m, first.ReportedStt);

        var equity = first.Imported[0];
        Assert.Equal(AssetCategory.EquityMutualFund, equity.AssetCategory);
        Assert.Equal(100m, equity.Units); // picks first Units column, not duplicate trailing column
        Assert.Equal(12_550.00m, equity.FairMarketValue2018);

        var gold = first.Imported[1];
        Assert.Equal(AssetCategory.GoldOrOtherFund, gold.AssetCategory);
        Assert.Null(gold.FairMarketValue2018);

        var debt = first.Imported[2];
        Assert.Equal(AssetCategory.DebtMutualFund, debt.AssetCategory);

        Assert.Contains(first.Warnings, w => w.Contains("Gold/Silver/Global/FoF", StringComparison.OrdinalIgnoreCase) && w.Contains("CA", StringComparison.Ordinal));
        Assert.Contains(first.Warnings, w => w.Contains("25.00", StringComparison.Ordinal));

        stream.Position = 0;
        var second = _importer.ImportXlsx(stream, first.Imported);
        Assert.Empty(second.Imported);
        Assert.Equal(3, second.DuplicateCount);
    }

    [Fact]
    public void ImportXlsx_UnrecognizedOrMalformed_ReturnsErrorsWithoutThrowing()
    {
        using var badZip = new MemoryStream(Encoding.UTF8.GetBytes("not a zip archive"));
        var badResult = _importer.ImportXlsx(badZip, []);
        Assert.Equal("Unknown", badResult.DetectedFormat);
        Assert.NotEmpty(badResult.Errors);
        Assert.Empty(badResult.Imported);

        using var unknownSheet = BuildXlsx(new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>
        {
            ["Summary"] = [["Hello", "World"]],
        }, useSharedStrings: true);
        var unknownResult = _importer.ImportXlsx(unknownSheet, []);
        Assert.Equal("Unrecognized", unknownResult.DetectedFormat);
        Assert.NotEmpty(unknownResult.Errors);
        Assert.Empty(unknownResult.Imported);
    }

    private static MemoryStream BuildXlsx(
        Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> sheets,
        bool useSharedStrings)
    {
        XNamespace mainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace pkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        var shared = new List<string>();
        var sharedIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int Intern(string s)
        {
            if (sharedIndex.TryGetValue(s, out var idx))
                return idx;
            idx = shared.Count;
            shared.Add(s);
            sharedIndex[s] = idx;
            return idx;
        }

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var sheetElems = new List<XElement>();
            var relElems = new List<XElement>();
            var i = 1;

            foreach (var (name, rows) in sheets)
            {
                var rId = $"rId{i}";
                var target = $"worksheets/sheet{i}.xml";
                sheetElems.Add(new XElement(mainNs + "sheet",
                    new XAttribute("name", name),
                    new XAttribute("sheetId", i),
                    new XAttribute(relNs + "id", rId)));
                relElems.Add(new XElement(pkgRelNs + "Relationship",
                    new XAttribute("Id", rId),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                    new XAttribute("Target", target)));

                var sheetData = new XElement(mainNs + "sheetData");
                for (var rIdx = 0; rIdx < rows.Count; rIdx++)
                {
                    var rowEl = new XElement(mainNs + "row", new XAttribute("r", rIdx + 1));
                    for (var cIdx = 0; cIdx < rows[rIdx].Count; cIdx++)
                    {
                        var val = rows[rIdx][cIdx];
                        var cellRef = $"{ColLetters(cIdx)}{rIdx + 1}";
                        if (useSharedStrings)
                        {
                            rowEl.Add(new XElement(mainNs + "c",
                                new XAttribute("r", cellRef),
                                new XAttribute("t", "s"),
                                new XElement(mainNs + "v", Intern(val))));
                        }
                        else
                        {
                            rowEl.Add(new XElement(mainNs + "c",
                                new XAttribute("r", cellRef),
                                new XAttribute("t", "inlineStr"),
                                new XElement(mainNs + "is", new XElement(mainNs + "t", val))));
                        }
                    }
                    sheetData.Add(rowEl);
                }

                WriteXml(zip, $"xl/{target}", new XDocument(new XElement(mainNs + "worksheet", sheetData)));
                i++;
            }

            if (useSharedStrings)
            {
                var sst = new XElement(mainNs + "sst",
                    shared.Select(s => new XElement(mainNs + "si", new XElement(mainNs + "t", s))));
                WriteXml(zip, "xl/sharedStrings.xml", new XDocument(sst));
            }

            WriteXml(zip, "xl/workbook.xml", new XDocument(new XElement(mainNs + "workbook", new XElement(mainNs + "sheets", sheetElems))));
            WriteXml(zip, "xl/_rels/workbook.xml.rels", new XDocument(new XElement(pkgRelNs + "Relationships", relElems)));
        }

        ms.Position = 0;
        return ms;
    }

    private static string ColLetters(int zeroBasedIndex)
    {
        var n = zeroBasedIndex + 1;
        var sb = new StringBuilder();
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    private static void WriteXml(ZipArchive zip, string entryPath, XDocument doc)
    {
        var entry = zip.CreateEntry(entryPath);
        using var s = entry.Open();
        doc.Save(s);
    }
}
