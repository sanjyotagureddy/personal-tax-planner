using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Income;

/// <summary>
/// Presumptive (Section 58, formerly 44ADA) and actual-expense consulting calculator,
/// eligibility checks, regime-switch warnings, and GST threshold/return tracker.
/// </summary>
public static class ConsultingCalculator
{
    public static ConsultingCalculationResult Calculate(
        string taxYear,
        IReadOnlyList<ConsultingReceipt> receipts,
        IReadOnlyList<ConsultingExpense> expenses,
        ConsultingSettings settings,
        TaxRuleProfile rule)
    {
        ArgumentNullException.ThrowIfNull(receipts);
        ArgumentNullException.ThrowIfNull(expenses);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rule);

        var p = rule.Presumptive ?? DefaultPresumptiveRules();
        var warnings = new List<ValidationWarning>();

        var grossReceipts = receipts.Sum(r => Math.Max(0m, r.AmountBeforeGst));
        var totalGst = receipts.Sum(r => Math.Max(0m, r.GstAmount));
        var totalTds = receipts.Sum(r => Math.Max(0m, r.TdsDeducted));
        var cashReceipts = receipts.Where(r => r.ReceiptMode == ReceiptMode.Cash).Sum(r => Math.Max(0m, r.AmountBeforeGst));
        var nonCashReceipts = grossReceipts - cashReceipts;
        var cashShare = grossReceipts > 0m ? cashReceipts / grossReceipts : 0m;

        var enhancedEligible = cashShare <= p.MaxCashReceiptShareForEnhanced;
        var applicableLimit = enhancedEligible ? p.EnhancedGrossReceiptLimit : p.BaseGrossReceiptLimit;
        var presumptiveEligible = grossReceipts <= applicableLimit;

        if (grossReceipts > 0m)
        {
            warnings.Add(new ValidationWarning(
                "ConsultingGstExclusionNote",
                WarningSeverity.Info,
                p.GstNote));
        }

        if (!presumptiveEligible)
        {
            warnings.Add(new ValidationWarning(
                "PresumptiveLimitExceeded",
                WarningSeverity.Error,
                string.Create(IndianFormat.Culture,
                    $"Gross receipts (₹{grossReceipts:N0}) exceed the ₹{applicableLimit:N0} {p.Citation} limit{(enhancedEligible ? "" : $" because cash receipts are {cashShare:P1} (> {p.MaxCashReceiptShareForEnhanced:P0})")}. Presumptive method is blocked — use Actual Expenses with books of account & tax audit.")));
        }
        else if (grossReceipts > 0m && grossReceipts >= applicableLimit * p.WarningThresholdShare)
        {
            warnings.Add(new ValidationWarning(
                "PresumptiveLimitApproaching",
                WarningSeverity.Warning,
                string.Create(IndianFormat.Culture,
                    $"Gross receipts (₹{grossReceipts:N0}) are at {grossReceipts / applicableLimit:P0} of the ₹{applicableLimit:N0} presumptive limit ({p.Citation}).")));
        }

        var deemedProfit = RoundingHelper.RoundRupee(grossReceipts * p.DeemedProfitRate);
        var overrideProfit = settings.DeclaredProfitOverride.HasValue
            ? Math.Max(0m, settings.DeclaredProfitOverride.Value)
            : (decimal?)null;

        var declaredPresumptive = overrideProfit.HasValue
            ? Math.Max(deemedProfit, overrideProfit.Value)
            : deemedProfit;

        var totalExpenses = expenses.Where(e => !e.IsDepreciation).Sum(e => Math.Max(0m, e.Amount));
        var totalDepreciation = expenses.Where(e => e.IsDepreciation).Sum(e => Math.Max(0m, e.Amount));
        var actualProfitRaw = grossReceipts - totalExpenses - totalDepreciation;
        var actualProfitTaxable = Math.Max(0m, actualProfitRaw);

        var selectedMethod = !presumptiveEligible ? ConsultingMethod.ActualExpenses : settings.Method;
        var taxableProfitUsed = selectedMethod == ConsultingMethod.PresumptiveSec58
            ? declaredPresumptive
            : actualProfitTaxable;

        var declaredBelow50 = (selectedMethod == ConsultingMethod.ActualExpenses && actualProfitTaxable < deemedProfit)
            || (selectedMethod == ConsultingMethod.PresumptiveSec58 && overrideProfit.HasValue && overrideProfit.Value < deemedProfit);

        var booksAndAuditRequired = !presumptiveEligible || declaredBelow50;
        if (booksAndAuditRequired && grossReceipts > 0m)
        {
            warnings.Add(new ValidationWarning(
                "BooksAndAuditRequired",
                WarningSeverity.Warning,
                "Declaring profit below 50% of receipts (or exceeding the presumptive limit) requires maintaining regular books of account and obtaining a tax audit if total income exceeds the basic exemption limit."));
        }

        if (grossReceipts > 0m)
        {
            var regimeNote = settings.HasUsedOneTimeSwitchBack
                ? $"Business/consulting income present: you have already used the one-time switch back to New Regime ({p.RegimeSwitchCitation})."
                : settings.HasOptedOutToOldRegime
                    ? $"Business/consulting income present: opted out to Old Regime. You may switch back to New Regime only once ({p.RegimeSwitchCitation})."
                    : $"Business/consulting income present: opting out of New Regime restricts switching back to once in a lifetime ({p.RegimeSwitchCitation}).";
            warnings.Add(new ValidationWarning(
                "BusinessRegimeSwitchWarning",
                WarningSeverity.Info,
                regimeNote));
        }

        // GST tracker (aggregate turnover includes domestic + export zero-rated supplies, excludes GST collected).
        var gstTurnover = grossReceipts;
        var gstThreshold = settings.IsSpecialCategoryState
            ? p.GstSpecialStateThresholdServices
            : p.GstRegistrationThresholdServices;
        var hasExports = receipts.Any(r => r.SupplyType == GstSupplyType.ExportZeroRated);
        var gstRegistrationRequired = gstTurnover > gstThreshold;

        if (gstRegistrationRequired && !settings.IsGstRegistered)
        {
            warnings.Add(new ValidationWarning(
                "GstRegistrationRequired",
                WarningSeverity.Warning,
                string.Create(IndianFormat.Culture,
                    $"Aggregate services turnover (₹{gstTurnover:N0}) crossed the ₹{gstThreshold:N0} GST registration threshold. Register for GST and file returns.")));
        }
        else if (!gstRegistrationRequired && gstTurnover > 0m && gstTurnover >= gstThreshold * p.WarningThresholdShare)
        {
            warnings.Add(new ValidationWarning(
                "GstThresholdApproaching",
                WarningSeverity.Info,
                string.Create(IndianFormat.Culture,
                    $"Aggregate services turnover (₹{gstTurnover:N0}) is at {gstTurnover / gstThreshold:P0} of the ₹{gstThreshold:N0} GST registration threshold.")));
        }

        if (hasExports)
        {
            warnings.Add(new ValidationWarning(
                "GstExportOfServices",
                WarningSeverity.Info,
                "Export of services detected (zero-rated supply). Exports count toward the ₹20L threshold; voluntary GST registration with an LUT allows exporting without paying IGST."));
        }

        var dueDates = BuildGstDueDates(taxYear, settings.IsQrmpFiler, p);

        return new ConsultingCalculationResult(
            GrossReceipts: grossReceipts,
            TotalGstCollected: totalGst,
            TotalTdsDeducted: totalTds,
            CashReceipts: cashReceipts,
            NonCashReceipts: nonCashReceipts,
            CashReceiptShare: cashShare,
            ApplicablePresumptiveLimit: applicableLimit,
            IsEnhancedLimitApplicable: enhancedEligible,
            IsPresumptiveEligible: presumptiveEligible,
            PresumptiveDeemedProfit: deemedProfit,
            PresumptiveDeclaredProfit: declaredPresumptive,
            TotalExpenses: totalExpenses,
            TotalDepreciation: totalDepreciation,
            ActualProfitRaw: actualProfitRaw,
            ActualProfitTaxable: actualProfitTaxable,
            SelectedMethod: selectedMethod,
            TaxableProfitUsed: taxableProfitUsed,
            BooksAndAuditRequired: booksAndAuditRequired,
            GstTurnover: gstTurnover,
            GstThreshold: gstThreshold,
            GstRegistrationRequired: gstRegistrationRequired,
            HasExportOfServices: hasExports,
            UpcomingGstDueDates: dueDates,
            Warnings: warnings);
    }

    private static List<GstReturnDueDate> BuildGstDueDates(string taxYear, bool isQrmp, PresumptiveRuleConfig p)
    {
        var ty = TaxYear.Parse(taxYear);
        var dates = new List<GstReturnDueDate>();
        if (isQrmp)
        {
            var quarters = new[]
            {
                ("Q1 (Apr–Jun)", new DateOnly(ty.StartYear, 7, 1)),
                ("Q2 (Jul–Sep)", new DateOnly(ty.StartYear, 10, 1)),
                ("Q3 (Oct–Dec)", new DateOnly(ty.StartYear + 1, 1, 1)),
                ("Q4 (Jan–Mar)", new DateOnly(ty.StartYear + 1, 4, 1)),
            };
            foreach (var (label, nextMonth) in quarters)
            {
                dates.Add(new GstReturnDueDate("GSTR-1 (QRMP)", label, new DateOnly(nextMonth.Year, nextMonth.Month, p.Gstr1QuarterlyDueDay)));
                dates.Add(new GstReturnDueDate("GSTR-3B (QRMP)", label, new DateOnly(nextMonth.Year, nextMonth.Month, p.Gstr3bQuarterlyDueDay)));
            }
        }
        else
        {
            foreach (var (year, month) in ty.Months)
            {
                var nextMonth = new DateOnly(year, month, 1).AddMonths(1);
                var periodLabel = new DateOnly(year, month, 1).ToString("MMM yyyy", IndianFormat.Culture);
                dates.Add(new GstReturnDueDate("GSTR-1", periodLabel, new DateOnly(nextMonth.Year, nextMonth.Month, p.Gstr1MonthlyDueDay)));
                dates.Add(new GstReturnDueDate("GSTR-3B", periodLabel, new DateOnly(nextMonth.Year, nextMonth.Month, p.Gstr3bMonthlyDueDay)));
            }
        }
        return dates;
    }

    public static PresumptiveRuleConfig DefaultPresumptiveRules() => new(
        Citation: "Sec. 58, Income-tax Act, 2025 (formerly Sec. 44ADA)",
        DeemedProfitRate: 0.50m,
        BaseGrossReceiptLimit: 5_000_000m,
        EnhancedGrossReceiptLimit: 7_500_000m,
        MaxCashReceiptShareForEnhanced: 0.05m,
        WarningThresholdShare: 0.80m,
        GstExcludedFromGrossReceipts: true,
        GstNote: "Gross receipts exclude GST collected; confirm treatment with your CA.",
        GstRegistrationThresholdServices: 2_000_000m,
        GstSpecialStateThresholdServices: 1_000_000m,
        Gstr1MonthlyDueDay: 11,
        Gstr1QuarterlyDueDay: 13,
        Gstr3bMonthlyDueDay: 20,
        Gstr3bQuarterlyDueDay: 22,
        RegimeSwitchCitation: "One-time switch-back restriction (Form 10-IEA / formerly Sec. 115BAC(6))",
        Sources: []);
}
