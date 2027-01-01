using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TaxPlanner.Application;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.StatementImports;

/// <summary>
/// Zero-dependency XLSX reader supporting Upstox Equities P&amp;L and FundsIndia MF Capital Gains statements.
/// Strips header PII (Name, PAN, UCC) and preserves only tax-relevant lot data.
/// </summary>
public sealed partial class BrokerStatementImporter : IBrokerStatementImporter
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    public BrokerImportResult ImportXlsx(Stream xlsxStream, IEnumerable<CapitalGainLot> existing)
    {
        ArgumentNullException.ThrowIfNull(xlsxStream);
        ArgumentNullException.ThrowIfNull(existing);

        Dictionary<string, List<Dictionary<int, string>>> sheets;
        try
        {
            sheets = ReadAllSheets(xlsxStream);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            return new BrokerImportResult("Unknown", null, [], 0, 0m, 0m, [], [$"Could not read XLSX file: {ex.Message}"]);
        }

        static string Key(CapitalGainLot l) =>
            string.Create(CultureInfo.InvariantCulture, $"{l.AssetCategory}|{l.SecurityName.Trim().ToUpperInvariant()}|{l.BuyDate:yyyy-MM-dd}|{l.SellDate:yyyy-MM-dd}|{l.BuyCost:F2}|{l.SaleValue:F2}");

        var seen = new HashSet<string>(existing.Select(Key), StringComparer.OrdinalIgnoreCase);

        if (sheets.TryGetValue("Equities", out var eqRows))
            return ParseUpstoxEquities(eqRows, seen, Key);

        if (sheets.TryGetValue("Transaction Level", out var txRows))
            return ParseFundsIndiaMf(txRows, seen, Key);

        return new BrokerImportResult(
            "Unrecognized",
            null,
            [],
            0,
            0m,
            0m,
            [],
            ["Unsupported XLSX layout. Expected Upstox ('Equities' sheet) or FundsIndia ('Transaction Level' sheet)."]);
    }

    private static BrokerImportResult ParseUpstoxEquities(
        List<Dictionary<int, string>> rows,
        HashSet<string> seen,
        Func<CapitalGainLot, string> keyFn)
    {
        var imported = new List<CapitalGainLot>();
        var warnings = new List<string>();
        var errors = new List<string>();
        var duplicates = 0;
        string? fy = null;
        decimal stt = 0m, nonSttCharges = 0m;
        var inCharges = false;
        var headerIndex = -1;
        var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var col0 = Cell(r, 0).Trim();
            var col1 = Cell(r, 1).Trim();

            if (col0.Equals("Financial Year", StringComparison.OrdinalIgnoreCase) && col1.Length == 4
                && int.TryParse(col1[..2], NumberStyles.None, CultureInfo.InvariantCulture, out var s))
            {
                fy = $"20{s:D2}-{col1[2..]}";
            }

            if (col0.Equals("Charges", StringComparison.OrdinalIgnoreCase))
            {
                inCharges = true;
                continue;
            }

            if (inCharges)
            {
                if (col0.Equals("TOTAL", StringComparison.OrdinalIgnoreCase))
                {
                    inCharges = false;
                    continue;
                }
                if (!col0.Equals("Description", StringComparison.OrdinalIgnoreCase) && TryParseAmount(col1, out var amt))
                {
                    if (col0.Contains("SECURITIES TRANSACTION TAX", StringComparison.OrdinalIgnoreCase) || col0.Equals("STT", StringComparison.OrdinalIgnoreCase))
                        stt += amt;
                    else
                        nonSttCharges += amt;
                }
            }

            if (col0.Equals("Scrip Name", StringComparison.OrdinalIgnoreCase) && r.Values.Any(v => v.Trim().Equals("Buy Date", StringComparison.OrdinalIgnoreCase)))
            {
                headerIndex = i;
                cols.Clear();
                foreach (var (idx, val) in r)
                {
                    if (!string.IsNullOrWhiteSpace(val))
                        cols[val.Trim()] = idx;
                }
                break;
            }
        }

        if (headerIndex < 0)
            return new BrokerImportResult("Upstox Equities", fy, [], 0, nonSttCharges, stt, warnings, ["Could not find the 'Scrip Name' header row on the Equities sheet."]);

        int Col(string name) => cols.TryGetValue(name, out var idx) ? idx : -1;

        for (var i = headerIndex + 1; i < rows.Count; i++)
        {
            var r = rows[i];
            var scrip = Cell(r, Col("Scrip Name")).Trim();
            if (string.IsNullOrWhiteSpace(scrip))
                continue;
            if (scrip.Equals("TOTAL", StringComparison.OrdinalIgnoreCase) || scrip.StartsWith("From ", StringComparison.OrdinalIgnoreCase))
                break;

            var buyDateText = Cell(r, Col("Buy Date"));
            var sellDateText = Cell(r, Col("Sell Date"));
            if (!TryParseBrokerDate(buyDateText, out var buyDate) || !TryParseBrokerDate(sellDateText, out var sellDate))
            {
                errors.Add($"Row {i + 1} ({scrip}): invalid Buy/Sell date ('{buyDateText}' / '{sellDateText}').");
                continue;
            }

            if (!TryParseAmount(Cell(r, Col("Buy Amt")), out var buyCost)
                || !TryParseAmount(Cell(r, Col("Sell Amt")), out var saleValue))
            {
                errors.Add($"Row {i + 1} ({scrip}): invalid Buy Amt or Sell Amt.");
                continue;
            }

            var qty = TryParseAmount(Cell(r, Col("Qty")), out var parsedQty) ? parsedQty : 0m;
            var symbol = Cell(r, Col("Symbol")).Trim();
            var label = string.IsNullOrWhiteSpace(symbol) ? scrip : symbol;

            var lot = new CapitalGainLot(AssetCategory.ListedEquity, label, buyDate, sellDate, buyCost, saleValue, null, 0m, qty, "Upstox Equities import");
            if (!seen.Add(keyFn(lot)))
            {
                duplicates++;
                continue;
            }
            imported.Add(lot);
        }

        if (nonSttCharges > 0m || stt > 0m)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"Statement charges: non-STT ₹{nonSttCharges:N2} (may be claimed as transfer expenses — not auto-split per lot); STT ₹{stt:N2} (not deductible for capital gains)."));
        }

        return new BrokerImportResult("Upstox Equities", fy, imported, duplicates, nonSttCharges, stt, warnings, errors);
    }

    private static BrokerImportResult ParseFundsIndiaMf(
        List<Dictionary<int, string>> rows,
        HashSet<string> seen,
        Func<CapitalGainLot, string> keyFn)
    {
        var imported = new List<CapitalGainLot>();
        var warnings = new List<string>();
        var errors = new List<string>();
        var duplicates = 0;
        string? fy = null;
        decimal stt = 0m;
        var headerIndex = -1;
        var cols = new List<(int Index, string Name)>();
        var nonEquityFoFCount = 0;

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var col0 = Cell(r, 0).Trim();
            var col1 = Cell(r, 1).Trim();

            if (col0.Equals("Period", StringComparison.OrdinalIgnoreCase))
            {
                var m = PeriodRegex().Match(col1);
                if (m.Success)
                    fy = $"{m.Groups[1].Value}-{m.Groups[2].Value[2..]}";
            }

            if (col0.Equals("Account Name", StringComparison.OrdinalIgnoreCase) && r.Values.Any(v => v.Trim().Equals("Scheme Name", StringComparison.OrdinalIgnoreCase)))
            {
                headerIndex = i;
                cols = [.. r.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value.Trim()))];
                break;
            }
        }

        if (headerIndex < 0)
            return new BrokerImportResult("FundsIndia MF", fy, [], 0, 0m, 0m, warnings, ["Could not find the 'Account Name' / 'Scheme Name' header row on 'Transaction Level'."]);

        int FirstCol(string name) => cols.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Index;
        int ColOf(string name)
        {
            var match = cols.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return string.IsNullOrEmpty(match.Name) ? -1 : match.Index;
        }

        for (var i = headerIndex + 1; i < rows.Count; i++)
        {
            var r = rows[i];
            var acct = Cell(r, FirstCol("Account Name")).Trim();
            var scheme = Cell(r, ColOf("Scheme Name")).Trim();
            if (string.IsNullOrWhiteSpace(scheme))
                continue;
            if (acct.Equals("FIFO Rule", StringComparison.OrdinalIgnoreCase) || scheme.StartsWith("For the purpose", StringComparison.OrdinalIgnoreCase))
                break;

            var buyDateText = Cell(r, ColOf("Purchase Date"));
            var sellDateText = Cell(r, ColOf("Sale Date"));
            if (!TryParseBrokerDate(buyDateText, out var buyDate) || !TryParseBrokerDate(sellDateText, out var sellDate))
            {
                errors.Add($"Row {i + 1} ({scheme}): invalid Purchase/Sale date.");
                continue;
            }

            if (!TryParseAmount(Cell(r, ColOf("Purchase Value")), out var buyCost)
                || !TryParseAmount(Cell(r, ColOf("Sale Value")), out var saleValue))
            {
                errors.Add($"Row {i + 1} ({scheme}): invalid Purchase/Sale value.");
                continue;
            }

            var units = TryParseAmount(Cell(r, ColOf("Units")), out var parsedUnits) ? parsedUnits : 0m;
            if (TryParseAmount(Cell(r, ColOf("STT")), out var rowStt))
                stt += rowStt;

            var assetType = Cell(r, ColOf("Asset Type")).Trim();
            AssetCategory cat;
            if (assetType.Equals("Equity", StringComparison.OrdinalIgnoreCase))
            {
                cat = AssetCategory.EquityMutualFund;
            }
            else if (IsGoldOrOtherFoF(scheme))
            {
                cat = AssetCategory.GoldOrOtherFund;
                nonEquityFoFCount++;
            }
            else
            {
                cat = AssetCategory.DebtMutualFund;
            }

            decimal? fmv2018 = null;
            if (buyDate <= new DateOnly(2018, 1, 31)
                && TryParseAmount(Cell(r, ColOf("Grandfathered NAV")), out var gfNav)
                && gfNav > 0m && units > 0m)
            {
                fmv2018 = Math.Round(gfNav * units, 2, MidpointRounding.AwayFromZero);
            }

            var lot = new CapitalGainLot(cat, scheme, buyDate, sellDate, buyCost, saleValue, fmv2018, 0m, units, "FundsIndia MF import");
            if (!seen.Add(keyFn(lot)))
            {
                duplicates++;
                continue;
            }
            imported.Add(lot);
        }

        if (nonEquityFoFCount > 0)
        {
            warnings.Add($"Classified {nonEquityFoFCount} Gold/Silver/Global/FoF lot(s) as GoldOrOtherFund (short-term ≤24 mo taxed at slab rate, NOT 20% equity STCG). Confirm with your CA.");
        }

        if (stt > 0m)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Reported STT ₹{stt:N2} is not deductible when computing capital gains."));
        }

        return new BrokerImportResult("FundsIndia MF", fy, imported, duplicates, 0m, stt, warnings, errors);
    }

    private static bool IsGoldOrOtherFoF(string scheme) =>
        scheme.Contains("Gold", StringComparison.OrdinalIgnoreCase)
        || scheme.Contains("Silver", StringComparison.OrdinalIgnoreCase)
        || scheme.Contains("Global", StringComparison.OrdinalIgnoreCase)
        || scheme.Contains("International", StringComparison.OrdinalIgnoreCase)
        || scheme.Contains("Fund of Fund", StringComparison.OrdinalIgnoreCase)
        || scheme.Contains("FoF", StringComparison.OrdinalIgnoreCase);

    private static string Cell(Dictionary<int, string> row, int col) =>
        col >= 0 && row.TryGetValue(col, out var val) ? val : string.Empty;

    private static bool TryParseAmount(string text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var cleaned = text.Replace("₹", "", StringComparison.Ordinal)
            .Replace(",", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseBrokerDate(string text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        string[] formats = ["dd-MM-yyyy", "dd-MMM-yyyy", "yyyy-MM-dd", "d-M-yyyy", "d-MMM-yyyy", "dd/MM/yyyy"];
        if (DateOnly.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        // Excel serial date fallback
        if (double.TryParse(trimmed, NumberStyles.Any, CultureInfo.InvariantCulture, out var serial) && serial > 20_000 && serial < 80_000)
        {
            date = DateOnly.FromDateTime(new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Utc).AddDays(serial));
            return true;
        }

        return false;
    }

    private static Dictionary<string, List<Dictionary<int, string>>> ReadAllSheets(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry is not null)
        {
            using var s = ssEntry.Open();
            var doc = XDocument.Load(s);
            foreach (var si in doc.Descendants(MainNs + "si"))
                sharedStrings.Add(string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value)));
        }

        var rels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (relsEntry is not null)
        {
            using var s = relsEntry.Open();
            var doc = XDocument.Load(s);
            foreach (var rel in doc.Descendants(PkgRelNs + "Relationship"))
            {
                var id = rel.Attribute("Id")?.Value;
                var target = rel.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                    rels[id] = target.TrimStart('/');
            }
        }

        var wbEntry = zip.GetEntry("xl/workbook.xml") ?? throw new InvalidDataException("Missing xl/workbook.xml.");
        var result = new Dictionary<string, List<Dictionary<int, string>>>(StringComparer.OrdinalIgnoreCase);
        using (var s = wbEntry.Open())
        {
            var doc = XDocument.Load(s);
            foreach (var sh in doc.Descendants(MainNs + "sheet"))
            {
                var name = sh.Attribute("name")?.Value;
                var rId = sh.Attribute(RelNs + "id")?.Value;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(rId) || !rels.TryGetValue(rId, out var target))
                    continue;

                var path = target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase) ? target : $"xl/{target}";
                var sheetEntry = zip.GetEntry(path);
                if (sheetEntry is null)
                    continue;

                using var shStream = sheetEntry.Open();
                var shDoc = XDocument.Load(shStream);
                var sheetRows = new List<Dictionary<int, string>>();
                foreach (var row in shDoc.Descendants(MainNs + "row"))
                {
                    var dict = new Dictionary<int, string>();
                    foreach (var c in row.Elements(MainNs + "c"))
                    {
                        var cellRef = c.Attribute("r")?.Value;
                        if (string.IsNullOrEmpty(cellRef))
                            continue;
                        var colIdx = ColumnIndex(cellRef);
                        var type = c.Attribute("t")?.Value;
                        string val;
                        if (type == "s")
                        {
                            var idxText = c.Element(MainNs + "v")?.Value;
                            val = int.TryParse(idxText, out var siIdx) && siIdx >= 0 && siIdx < sharedStrings.Count
                                ? sharedStrings[siIdx]
                                : string.Empty;
                        }
                        else if (type == "inlineStr")
                        {
                            val = string.Concat(c.Descendants(MainNs + "t").Select(t => t.Value));
                        }
                        else
                        {
                            val = c.Element(MainNs + "v")?.Value ?? string.Empty;
                        }
                        dict[colIdx] = val;
                    }
                    if (dict.Count > 0)
                        sheetRows.Add(dict);
                }
                result[name] = sheetRows;
            }
        }

        return result;
    }

    private static int ColumnIndex(string cellRef)
    {
        var idx = 0;
        foreach (var ch in cellRef)
        {
            if (!char.IsLetter(ch))
                break;
            idx = (idx * 26) + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return idx - 1;
    }

    [GeneratedRegex(@"(\d{4})\s+to\s+\d{2}-[A-Za-z]{3}-(\d{4})")]
    private static partial Regex PeriodRegex();
}
