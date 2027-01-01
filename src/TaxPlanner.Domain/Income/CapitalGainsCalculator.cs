using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using System.Globalization;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Income;

public enum GainClassification
{
    Unrealized,
    EquityStcgSec196,
    EquityLtcgSec198,
    SlabRate,
    OtherLtcg,
    NeedsConfirmation
}

public sealed record ClassifiedCapitalGain(
    CapitalGainLot Lot,
    GainClassification Classification,
    decimal EffectiveCost,
    decimal GainOrLoss,
    int HoldingMonths,
    string Note);

public sealed record CapitalGainsSummary(
    List<ClassifiedCapitalGain> ClassifiedLots,
    decimal GrossStcgEquity,
    decimal GrossLtcgEquity,
    decimal SlabRateGains,
    decimal OtherLtcgGains,
    decimal NetStcgEquity,
    decimal NetLtcgEquityBeforeExemption,
    decimal LtcgExemptionApplied,
    decimal TaxableLtcgEquity,
    decimal CarryForwardShortTermLoss,
    decimal CarryForwardLongTermLoss,
    int CarryForwardYears,
    List<ValidationWarning> Warnings);

public sealed record CapitalGainsCsvImportResult(
    List<CapitalGainLot> Imported,
    int DuplicateCount,
    List<string> Errors,
    string DetectedFormat = "Generic CSV",
    string? StatementTaxYear = null,
    decimal ReportedStt = 0m,
    List<string>? Warnings = null);

/// <summary>
/// Capital gains classifier, Jan 31 2018 grandfathering, FIFO unit matcher,
/// loss set-off with 8-year carry-forward, and CSV importer with duplicate detection.
/// </summary>
public static class CapitalGainsCalculator
{
    public const decimal SavingsInterestOldMax = 10_000m;

    public static CapitalGainsSummary Calculate(
        IReadOnlyList<CapitalGainLot> lots,
        decimal broughtForwardStcl,
        decimal broughtForwardLtcl,
        TaxRuleProfile rule)
    {
        ArgumentNullException.ThrowIfNull(lots);
        ArgumentNullException.ThrowIfNull(rule);

        var cg = rule.CapitalGains ?? DefaultRules();
        var debtCutoff = DateOnly.TryParse(cg.DebtFundSlabRateCutoffDate, out var dc) ? dc : new DateOnly(2023, 4, 1);
        var gfDate = DateOnly.TryParse(cg.GrandfatheredFmvDate, out var gf) ? gf : new DateOnly(2018, 1, 31);

        var classified = new List<ClassifiedCapitalGain>(lots.Count);
        var warnings = new List<ValidationWarning>();

        decimal rawStcgEq = 0m, rawLtcgEq = 0m, otherStcgPos = 0m, otherLtcgPos = 0m;
        decimal otherStcl = 0m, otherLtcl = 0m;

        foreach (var lot in lots)
        {
            if (!lot.SellDate.HasValue)
            {
                classified.Add(new ClassifiedCapitalGain(lot, GainClassification.Unrealized, lot.BuyCost, 0m, 0, "Open holding"));
                continue;
            }

            var sell = lot.SellDate.Value;
            var holdingMonths = CalculateHoldingMonths(lot.BuyDate, sell);
            var effectiveCost = lot.BuyCost + lot.TransferExpenses;
            var note = string.Empty;

            // 31 Jan 2018 grandfathering for listed equity / equity-oriented funds bought on or before 31 Jan 2018
            if (lot.AssetCategory is AssetCategory.ListedEquity or AssetCategory.EquityMutualFund
                && lot.BuyDate <= gfDate
                && lot.FairMarketValue2018.HasValue)
            {
                var cappedFmv = Math.Min(lot.FairMarketValue2018.Value, lot.SaleValue);
                var grandfathered = Math.Max(lot.BuyCost, cappedFmv);
                effectiveCost = grandfathered + lot.TransferExpenses;
                note = "Jan 2018 FMV grandfathering applied";
            }

            var gain = lot.SaleValue - effectiveCost;

            switch (lot.AssetCategory)
            {
                case AssetCategory.ListedEquity or AssetCategory.EquityMutualFund:
                    if (sell > lot.BuyDate.AddMonths(cg.EquityLongTermHoldingMonths))
                    {
                        rawLtcgEq += gain;
                        classified.Add(new ClassifiedCapitalGain(lot, GainClassification.EquityLtcgSec198, effectiveCost, gain, holdingMonths,
                            string.IsNullOrEmpty(note) ? cg.LtcgEquityCitation : note));
                    }
                    else
                    {
                        rawStcgEq += gain;
                        classified.Add(new ClassifiedCapitalGain(lot, GainClassification.EquityStcgSec196, effectiveCost, gain, holdingMonths, cg.StcgEquityCitation));
                    }
                    break;

                case AssetCategory.DebtMutualFund when lot.BuyDate >= debtCutoff:
                    if (gain >= 0m) otherStcgPos += gain;
                    else otherStcl += -gain;
                    classified.Add(new ClassifiedCapitalGain(lot, GainClassification.SlabRate, effectiveCost, gain, holdingMonths, "Debt fund bought on/after 1 Apr 2023 — slab rate"));
                    break;

                case AssetCategory.DebtMutualFund:
                case AssetCategory.GoldOrOtherFund:
                case AssetCategory.UnlistedEquity:
                    if (sell > lot.BuyDate.AddMonths(24))
                    {
                        if (gain >= 0m) otherLtcgPos += gain;
                        else otherLtcl += -gain;
                        classified.Add(new ClassifiedCapitalGain(lot, GainClassification.OtherLtcg, effectiveCost, gain, holdingMonths, "Long-term (>24 mo) — 12.5% (no ₹1.25L exemption); confirm with CA"));
                    }
                    else
                    {
                        if (gain >= 0m) otherStcgPos += gain;
                        else otherStcl += -gain;
                        classified.Add(new ClassifiedCapitalGain(lot, GainClassification.SlabRate, effectiveCost, gain, holdingMonths, "Short-term (≤24 mo) — slab rate; confirm with CA"));
                    }
                    warnings.Add(new ValidationWarning(
                        "NonEquityGainConfirm",
                        WarningSeverity.Info,
                        $"Lot '{lot.SecurityName}' ({lot.AssetCategory}) uses default holding-period rules; confirm category treatment with your CA."));
                    break;

                default:
                    classified.Add(new ClassifiedCapitalGain(lot, GainClassification.NeedsConfirmation, effectiveCost, gain, holdingMonths, "Confirm rule before filing"));
                    break;
            }
        }

        // Loss set-off (each loss counted ONCE in its pool, never double-subtracted from gains):
        // STCL offsets STCG first (slab STCG, then equity STCG 20%), then LTCG (other LTCG, then equity LTCG).
        // LTCL offsets LTCG only (other LTCG first, then equity LTCG).
        var stclPool = Math.Max(0m, -rawStcgEq) + otherStcl + Math.Max(0m, broughtForwardStcl);

        var stclUsedOnSlabStcg = Math.Min(stclPool, otherStcgPos);
        var netSlabStcg = otherStcgPos - stclUsedOnSlabStcg;
        stclPool -= stclUsedOnSlabStcg;

        var positiveStcgEq = Math.Max(0m, rawStcgEq);
        var stclUsedOnStcgEq = Math.Min(stclPool, positiveStcgEq);
        var netStcgEq = positiveStcgEq - stclUsedOnStcgEq;
        stclPool -= stclUsedOnStcgEq;

        var ltclPool = Math.Max(0m, -rawLtcgEq) + otherLtcl + Math.Max(0m, broughtForwardLtcl);

        var ltclUsedOnOtherLtcg = Math.Min(ltclPool, otherLtcgPos);
        var otherLtcgAfterLtcl = otherLtcgPos - ltclUsedOnOtherLtcg;
        ltclPool -= ltclUsedOnOtherLtcg;

        var positiveLtcgEq = Math.Max(0m, rawLtcgEq);
        var ltclUsedOnLtcgEq = Math.Min(ltclPool, positiveLtcgEq);
        var ltcgEqAfterLtcl = positiveLtcgEq - ltclUsedOnLtcgEq;
        ltclPool -= ltclUsedOnLtcgEq;

        var stclUsedOnOtherLtcg = Math.Min(stclPool, otherLtcgAfterLtcl);
        var netOtherLtcg = otherLtcgAfterLtcl - stclUsedOnOtherLtcg;
        stclPool -= stclUsedOnOtherLtcg;

        var stclUsedOnLtcgEq = Math.Min(stclPool, ltcgEqAfterLtcl);
        var netLtcgBeforeExempt = ltcgEqAfterLtcl - stclUsedOnLtcgEq;
        stclPool -= stclUsedOnLtcgEq;

        var exemptionApplied = Math.Min(cg.LtcgEquityAnnualExemption, netLtcgBeforeExempt);
        var taxableLtcg = Math.Max(0m, netLtcgBeforeExempt - exemptionApplied);

        return new CapitalGainsSummary(
            ClassifiedLots: classified,
            GrossStcgEquity: rawStcgEq,
            GrossLtcgEquity: rawLtcgEq,
            SlabRateGains: netSlabStcg,
            OtherLtcgGains: netOtherLtcg,
            NetStcgEquity: netStcgEq,
            NetLtcgEquityBeforeExemption: netLtcgBeforeExempt,
            LtcgExemptionApplied: exemptionApplied,
            TaxableLtcgEquity: taxableLtcg,
            CarryForwardShortTermLoss: stclPool,
            CarryForwardLongTermLoss: ltclPool,
            CarryForwardYears: cg.LossCarryForwardYears,
            Warnings: warnings.DistinctBy(w => w.Message).ToList());
    }

    /// <summary>Matches buy lots oldest-first (FIFO) against a sale of <paramref name="unitsToSell"/> units.</summary>
    public static List<CapitalGainLot> MatchFifo(
        IEnumerable<CapitalGainLot> availableBuyLots,
        string securityName,
        DateOnly sellDate,
        decimal unitsToSell,
        decimal salePricePerUnit,
        decimal totalTransferExpenses = 0m)
    {
        var remaining = unitsToSell;
        var matched = new List<CapitalGainLot>();
        var ordered = availableBuyLots
            .Where(l => !l.SellDate.HasValue && string.Equals(l.SecurityName, securityName, StringComparison.OrdinalIgnoreCase) && l.Units > 0m)
            .OrderBy(l => l.BuyDate);

        foreach (var buy in ordered)
        {
            if (remaining <= 0m)
                break;

            var qty = Math.Min(buy.Units, remaining);
            var costShare = RoundingHelper.RoundPaise(buy.BuyCost * (qty / buy.Units));
            var saleShare = RoundingHelper.RoundPaise(qty * salePricePerUnit);
            var expShare = unitsToSell > 0m ? RoundingHelper.RoundPaise(totalTransferExpenses * (qty / unitsToSell)) : 0m;
            var fmvShare = buy.FairMarketValue2018.HasValue
                ? RoundingHelper.RoundPaise(buy.FairMarketValue2018.Value * (qty / buy.Units))
                : (decimal?)null;

            matched.Add(buy with
            {
                SellDate = sellDate,
                Units = qty,
                BuyCost = costShare,
                SaleValue = saleShare,
                TransferExpenses = expShare,
                FairMarketValue2018 = fmvShare,
            });
            remaining -= qty;
        }

        return matched;
    }

    /// <summary>Parses a capital-gains CSV statement (generic or Income Tax Portal AIS SFT export) and skips exact duplicates already present in <paramref name="existing"/>.</summary>
    public static CapitalGainsCsvImportResult ImportCsv(string csvContent, IEnumerable<CapitalGainLot> existing)
    {
        ArgumentNullException.ThrowIfNull(csvContent);
        ArgumentNullException.ThrowIfNull(existing);

        var imported = new List<CapitalGainLot>();
        var errors = new List<string>();
        var duplicates = 0;

        static string Key(CapitalGainLot l) =>
            string.Create(CultureInfo.InvariantCulture, $"{l.AssetCategory}|{l.SecurityName.Trim().ToUpperInvariant()}|{l.BuyDate:yyyy-MM-dd}|{l.SellDate:yyyy-MM-dd}|{l.BuyCost:F2}|{l.SaleValue:F2}");

        var seen = new HashSet<string>(existing.Select(Key), StringComparer.OrdinalIgnoreCase);
        var cleaned = csvContent.TrimStart('\uFEFF');
        var lines = cleaned.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Auto-detect Income Tax Portal AIS SFT CSV (optional "L2 level information" banner row followed by header row)
        var aisHeaderIndex = -1;
        for (var i = 0; i < Math.Min(5, lines.Length); i++)
        {
            if (lines[i].Contains("Information Code", StringComparison.OrdinalIgnoreCase)
                && lines[i].Contains("Date of Sale/Transfer", StringComparison.OrdinalIgnoreCase)
                && lines[i].Contains("Cost of Acquisition", StringComparison.OrdinalIgnoreCase))
            {
                aisHeaderIndex = i;
                break;
            }
        }
        if (aisHeaderIndex >= 0)
            return ImportAisSftCsv(lines, aisHeaderIndex, seen, Key);

        // Auto-detect AIS SFT Purchase summary CSV (e.g. SFT-2518(Pur)): informational only, never import as CG lots
        for (var i = 0; i < Math.Min(5, lines.Length); i++)
        {
            if (lines[i].Contains("Information Code", StringComparison.OrdinalIgnoreCase)
                && lines[i].Contains("Total Purchase Amount", StringComparison.OrdinalIgnoreCase))
            {
                return AcknowledgeAisSftPurchaseCsv(lines, i);
            }
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (i == 0 && line.StartsWith("AssetCategory", StringComparison.OrdinalIgnoreCase))
                continue;

            var cols = SplitCsvLine(line);
            if (cols.Count < 6)
            {
                errors.Add($"Line {i + 1}: expected at least 6 columns (AssetCategory,SecurityName,BuyDate,SellDate,BuyCost,SaleValue).");
                continue;
            }

            if (!Enum.TryParse<AssetCategory>(cols[0].Trim(), ignoreCase: true, out var cat))
            {
                errors.Add($"Line {i + 1}: unknown AssetCategory '{cols[0].Trim()}'.");
                continue;
            }

            if (!DateOnly.TryParse(cols[2].Trim(), CultureInfo.InvariantCulture, out var buyDate))
            {
                errors.Add($"Line {i + 1}: invalid BuyDate '{cols[2].Trim()}'.");
                continue;
            }

            DateOnly? sellDate = null;
            if (!string.IsNullOrWhiteSpace(cols[3]))
            {
                if (!DateOnly.TryParse(cols[3].Trim(), CultureInfo.InvariantCulture, out var sd))
                {
                    errors.Add($"Line {i + 1}: invalid SellDate '{cols[3].Trim()}'.");
                    continue;
                }
                sellDate = sd;
            }

            if (!TryParseCsvDecimal(cols[4], out var buyCost)
                || !TryParseCsvDecimal(cols[5], out var saleValue))
            {
                errors.Add($"Line {i + 1}: invalid BuyCost or SaleValue.");
                continue;
            }

            decimal? fmv2018 = cols.Count > 6 && TryParseCsvDecimal(cols[6], out var fmv) ? fmv : null;
            decimal expenses = cols.Count > 7 && TryParseCsvDecimal(cols[7], out var exp) ? exp : 0m;
            decimal units = cols.Count > 8 && TryParseCsvDecimal(cols[8], out var u) ? u : 0m;
            string note = cols.Count > 9 ? cols[9].Trim() : string.Empty;

            var lot = new CapitalGainLot(cat, cols[1].Trim(), buyDate, sellDate, buyCost, saleValue, fmv2018, expenses, units, note);
            if (!seen.Add(Key(lot)))
            {
                duplicates++;
                continue;
            }
            imported.Add(lot);
        }

        return new CapitalGainsCsvImportResult(imported, duplicates, errors);
    }

    private static CapitalGainsCsvImportResult ImportAisSftCsv(
        string[] lines,
        int headerIndex,
        HashSet<string> seen,
        Func<CapitalGainLot, string> keyFn)
    {
        var headers = SplitCsvLine(lines[headerIndex]);
        var colMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var c = 0; c < headers.Count; c++)
        {
            var h = headers[c].Trim();
            if (!string.IsNullOrEmpty(h) && !colMap.ContainsKey(h))
                colMap[h] = c;
        }

        string Col(List<string> row, string name) =>
            colMap.TryGetValue(name, out var idx) && idx < row.Count ? row[idx].Trim() : string.Empty;

        var imported = new List<CapitalGainLot>();
        var errors = new List<string>();
        var warnings = new List<string>();
        var duplicates = 0;
        var skippedInactive = 0;
        var skippedOtherCategory = 0;
        var inferredBuyDateCount = 0;
        var nonEquityCount = 0;
        decimal reportedStt = 0m;
        var saleYears = new HashSet<string>(StringComparer.Ordinal);
        string[] dateFormats = ["dd-MMM-yyyy", "d-MMM-yyyy", "dd-MM-yyyy", "yyyy-MM-dd", "dd/MM/yyyy"];

        for (var i = headerIndex + 1; i < lines.Length; i++)
        {
            var row = SplitCsvLine(lines[i]);
            if (row.Count == 0 || row.All(string.IsNullOrWhiteSpace))
                continue;

            var status = Col(row, "Status");
            if (!string.IsNullOrEmpty(status) && !status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            {
                skippedInactive++;
                continue;
            }

            var category = Col(row, "Information Category");
            if (!string.IsNullOrEmpty(category) && !category.Contains("Sale of securities", StringComparison.OrdinalIgnoreCase))
            {
                skippedOtherCategory++;
                continue;
            }

            var sellDateText = Col(row, "Date of Sale/Transfer");
            if (!DateOnly.TryParseExact(sellDateText, dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sellDate))
            {
                errors.Add($"Line {i + 1}: invalid Date of Sale/Transfer '{sellDateText}'.");
                continue;
            }

            var securityName = Col(row, "Security Name (Security Code)");
            if (string.IsNullOrWhiteSpace(securityName))
            {
                errors.Add($"Line {i + 1}: missing Security Name.");
                continue;
            }

            var modifiedText = Col(row, "Sales Consideration - Modified");
            var reportedText = Col(row, "Sales Consideration - Reported by Source");
            var hasModified = !string.IsNullOrWhiteSpace(modifiedText) && TryParseCsvDecimal(modifiedText, out var modVal) && modVal >= 0m;
            decimal saleValue;
            if (hasModified)
            {
                _ = TryParseCsvDecimal(modifiedText, out saleValue);
            }
            else if (!TryParseCsvDecimal(reportedText, out saleValue))
            {
                errors.Add($"Line {i + 1} ({securityName}): invalid Sales Consideration '{reportedText}'.");
                continue;
            }

            if (!TryParseCsvDecimal(Col(row, "Cost of Acquisition"), out var buyCost))
            {
                errors.Add($"Line {i + 1} ({securityName}): invalid Cost of Acquisition.");
                continue;
            }

            var units = TryParseCsvDecimal(Col(row, "Quantity"), out var parsedUnits) ? parsedUnits : 0m;
            if (TryParseCsvDecimal(Col(row, "STT"), out var rowStt) && rowStt > 0m)
                reportedStt += rowStt;

            decimal? fmv2018 = TryParseCsvDecimal(Col(row, "Fair Market Value"), out var parsedFmv) && parsedFmv > 0m
                ? parsedFmv
                : null;

            var infoCode = Col(row, "Information Code");
            var infoDesc = Col(row, "Information Description");
            var securityClass = Col(row, "Security Class");
            var assetType = Col(row, "Asset Type");
            var isLongTerm = assetType.Contains("Long", StringComparison.OrdinalIgnoreCase);

            var isEquity = securityClass.Contains("Equity", StringComparison.OrdinalIgnoreCase)
                && !securityClass.Contains("Other", StringComparison.OrdinalIgnoreCase);
            AssetCategory cat;
            DateOnly buyDate;
            if (isEquity)
            {
                var isMf = infoCode.Contains("(M)", StringComparison.OrdinalIgnoreCase)
                    || infoDesc.Contains("unit", StringComparison.OrdinalIgnoreCase)
                    || infoDesc.Contains("RTA", StringComparison.OrdinalIgnoreCase);
                cat = isMf ? AssetCategory.EquityMutualFund : AssetCategory.ListedEquity;
                buyDate = isLongTerm ? sellDate.AddMonths(-13) : sellDate;
            }
            else
            {
                var isPlainDebt = securityName.Contains("Debt", StringComparison.OrdinalIgnoreCase)
                    || securityName.Contains("Liquid", StringComparison.OrdinalIgnoreCase)
                    || securityName.Contains("Bond", StringComparison.OrdinalIgnoreCase)
                    || securityName.Contains("Gilt", StringComparison.OrdinalIgnoreCase)
                    || securityName.Contains("Overnight", StringComparison.OrdinalIgnoreCase)
                    || securityName.Contains("Money Market", StringComparison.OrdinalIgnoreCase);
                cat = isPlainDebt ? AssetCategory.DebtMutualFund : AssetCategory.GoldOrOtherFund;
                buyDate = isLongTerm ? sellDate.AddMonths(-25) : sellDate;
                nonEquityCount++;
            }

            inferredBuyDateCount++;
            var fyStart = sellDate.Month >= 4 ? sellDate.Year : sellDate.Year - 1;
            saleYears.Add(string.Create(CultureInfo.InvariantCulture, $"{fyStart}-{(fyStart + 1) % 100:D2}"));

            var note = $"AIS {infoCode} ({assetType}; buy date inferred)";
            var lot = new CapitalGainLot(cat, securityName, buyDate, sellDate, buyCost, saleValue, fmv2018, 0m, units, note);
            if (!seen.Add(keyFn(lot)))
            {
                duplicates++;
                continue;
            }
            imported.Add(lot);
        }

        if (inferredBuyDateCount > 0)
            warnings.Add($"AIS SFT omits purchase dates — BuyDate was inferred from AIS Asset Type (Short/Long term). Replace with broker/RTA dates if needed.");
        if (nonEquityCount > 0)
            warnings.Add($"Classified {nonEquityCount} 'Other Units' lot(s) as non-equity (Gold/Other or Debt — STCG ≤24 mo at slab rate, LTCG >24 mo at 12.5%). Confirm Hybrid/Multi-Asset fund equity share with your CA.");
        if (skippedInactive > 0)
            warnings.Add($"Skipped {skippedInactive} non-Active AIS row(s).");
        if (skippedOtherCategory > 0)
            warnings.Add($"Skipped {skippedOtherCategory} non-capital-gain AIS row(s).");
        if (reportedStt > 0m)
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Reported STT ₹{reportedStt:N2} is not deductible for capital gains."));

        var statementTy = saleYears.Count == 1 ? saleYears.Single() : (saleYears.Count > 1 ? string.Join(", ", saleYears.Order()) : null);
        return new CapitalGainsCsvImportResult(imported, duplicates, errors, "AIS SFT CSV", statementTy, reportedStt, warnings);
    }

    private static CapitalGainsCsvImportResult AcknowledgeAisSftPurchaseCsv(string[] lines, int headerIndex)
    {
        var headers = SplitCsvLine(lines[headerIndex]);
        var colMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var c = 0; c < headers.Count; c++)
        {
            var h = headers[c].Trim();
            if (!string.IsNullOrEmpty(h) && !colMap.ContainsKey(h))
                colMap[h] = c;
        }

        string Col(List<string> row, string name) =>
            colMap.TryGetValue(name, out var idx) && idx < row.Count ? row[idx].Trim() : string.Empty;

        decimal totalPurchase = 0m;
        var rowCount = 0;
        for (var i = headerIndex + 1; i < lines.Length; i++)
        {
            var row = SplitCsvLine(lines[i]);
            if (row.Count == 0 || row.All(string.IsNullOrWhiteSpace))
                continue;
            var status = Col(row, "Status");
            if (!string.IsNullOrEmpty(status) && !status.Equals("Active", StringComparison.OrdinalIgnoreCase))
                continue;

            var modText = Col(row, "Total Purchase Amount - Modified");
            var repText = Col(row, "Total Purchase Amount - Reported by Source");
            if (!string.IsNullOrWhiteSpace(modText) && TryParseCsvDecimal(modText, out var modAmt))
                totalPurchase += modAmt;
            else if (TryParseCsvDecimal(repText, out var repAmt))
                totalPurchase += repAmt;
            rowCount++;
        }

        var msg = string.Create(CultureInfo.InvariantCulture,
            $"Purchases ({rowCount} row(s), ₹{totalPurchase:N0}) are informational SFT summaries — NOT taxable capital gain events, so 0 lots were imported. Import your SFT Sale CSV (e.g. SFT-2518-OTU) instead to avoid double-counting.");
        return new CapitalGainsCsvImportResult([], 0, [], "AIS SFT Purchase Summary", null, 0m, [msg]);
    }

    private static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }
        result.Add(current.ToString());
        return result;
    }

    private static bool TryParseCsvDecimal(string text, out decimal value)
    {
        var cleaned = text.Replace("₹", "", StringComparison.Ordinal)
            .Replace(",", "", StringComparison.Ordinal)
            .Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }

    private static int CalculateHoldingMonths(DateOnly buy, DateOnly sell)
    {
        var months = (sell.Year - buy.Year) * 12 + (sell.Month - buy.Month);
        if (sell.Day < buy.Day)
            months--;
        return Math.Max(0, months);
    }

    public static CapitalGainsRuleConfig DefaultRules() => new(
        StcgEquityRate: 0.20m,
        StcgEquityCitation: "Sec. 196, Income-tax Act, 2025 (formerly Sec. 111A)",
        LtcgEquityRate: 0.125m,
        LtcgEquityAnnualExemption: 125_000m,
        LtcgEquityCitation: "Sec. 198, Income-tax Act, 2025 (formerly Sec. 112A)",
        EquityLongTermHoldingMonths: 12,
        DebtFundSlabRateCutoffDate: "2023-04-01",
        GrandfatheredFmvDate: "2018-01-31",
        SpecialRateSurchargeCap: 0.15m,
        SurchargeCapCitation: "15% surcharge cap on equity STCG/LTCG (Sec. 196/198) and dividends",
        RebateCitation: "Sec. 156, Income-tax Act, 2025 (formerly Sec. 87A) — slab tax only in New Regime",
        LossCarryForwardYears: 8,
        Sources: []);
}
