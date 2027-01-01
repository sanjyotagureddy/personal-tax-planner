using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Planning;

public sealed record TaxSuggestion(
    string RuleKey,
    string Title,
    TaxRegime? RegimeApplicability,
    decimal EstimatedTaxSaving,
    decimal CashOutlay,
    string LockIn,
    string Conditions,
    string ActionNeeded,
    string ProofChecklist,
    string Caveat);

public static class SuggestionEngine
{
    public static List<TaxSuggestion> Generate(TaxCalculationInput input, TaxComparisonResult current)
    {
        var suggestions = new List<TaxSuggestion>();
        var rule = input.RuleProfile;
        var limits = rule.DeductionLimits;
        var summary = current.SalarySummary;

        static decimal BestTax(TaxComparisonResult r) =>
            Math.Min(r.NewRegime.TotalTaxRounded, r.OldRegime.TotalTaxRounded);
        static decimal NetSaving(TaxComparisonResult before, TaxComparisonResult after) =>
            Math.Max(0m, BestTax(before) - BestTax(after));
        string NoBenefitCaveat(string extra) =>
            $"No benefit at your current income, rent, and deductions — {current.RecommendedRegime} Regime stays cheaper even after this deduction. {extra}";

        // 1. Regime selection
        if (current.AnnualSavings > 0m)
        {
            var other = current.RecommendedRegime == TaxRegime.New ? TaxRegime.Old : TaxRegime.New;
            suggestions.Add(new TaxSuggestion(
                RuleKey: "regime-selection",
                Title: $"Opt for {current.RecommendedRegime} Regime over {other}",
                RegimeApplicability: current.RecommendedRegime,
                EstimatedTaxSaving: current.AnnualSavings,
                CashOutlay: 0m,
                LockIn: "None",
                Conditions: "Based on your current salary, rent, and entered deductions.",
                ActionNeeded: $"Confirm {current.RecommendedRegime} Regime preference with payroll before the next TDS window.",
                ProofChecklist: current.RecommendedRegime == TaxRegime.Old
                    ? "Form 124 declaration & supporting proofs for HRA/deductions."
                    : "None required for standard New Regime.",
                Caveat: "Zero cash outlay. Re-evaluate if rent or deductions change mid-year."));
        }

        // 2. Employer NPS (Sec. 124(1)) — available in BOTH regimes
        if (summary.Basic > 0m)
        {
            var targetRate = limits.Sec124EmployerNpsNewRate;
            var maxNewNps = RoundingHelper.RoundRupee(summary.Basic * targetRate);
            var existingNps = summary.EmployerNps;
            var headroom = Math.Max(0m, maxNewNps - existingNps);
            var capLeft = Math.Max(0m, rule.EmployerContributionCap.AnnualLimit - summary.CombinedEmployerRetirementContributions);
            var feasibleNps = Math.Min(headroom, capLeft);

            if (feasibleNps >= 10_000m && input.SalaryPeriods.Count == 1)
            {
                var p = input.SalaryPeriods[0];
                var curBasket = SalaryCalculator.SumComponent(p, SalaryComponentCode.Basket);
                if (curBasket >= feasibleNps)
                {
                    var restructured = SalaryPeriod.FromSimple(
                        p.EmployerName, p.StartDate, p.EndDate,
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.Basic),
                        curBasket - feasibleNps,
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.Hra),
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.EmployerPf),
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.Gratuity),
                        existingNps + feasibleNps,
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.EmployeePf),
                        p.ProfessionalTaxAnnual,
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.OtherCash),
                        SalaryCalculator.SumComponent(p, SalaryComponentCode.Superannuation),
                        p.PfMode, p.PfRate, p.GratuityRate, p.MinWageRatio, p.IsPreviousEmployer);

                    var after = TaxEngine.Compare(input with { SalaryPeriods = [restructured] });
                    var saving = NetSaving(current, after);
                    var wageBreach = after.SharedWarnings.Any(w => w.Code == "WageRuleBreach");
                    var caveat = saving == 0m
                        ? NoBenefitCaveat("Restructuring into corporate NPS does not lower your cheaper regime's tax.")
                        : wageBreach
                            ? "Warning: carving this amount from Basket drops Wages below the 50% Labour Code floor. Verify structure with HR before opting in."
                            : "Reduces monthly in-hand cash because contribution is locked inside NPS. Do not add together with other suggestions if caps/surcharges interact.";
                    suggestions.Add(new TaxSuggestion(
                        RuleKey: "sec124-employer-nps",
                        Title: string.Create(IndianFormat.Culture, $"Restructure up to ₹{feasibleNps:N0} into Employer NPS (Sec. 124(1))"),
                        RegimeApplicability: after.RecommendedRegime,
                        EstimatedTaxSaving: saving,
                        CashOutlay: feasibleNps,
                        LockIn: "Long-term (NPS Tier-I until retirement, subject to partial-withdrawal rules)",
                        Conditions: string.Create(IndianFormat.Culture, $"Employer must offer corporate NPS (up to {targetRate:P0} of Basic in New Regime; {limits.Sec124EmployerNpsOldPrivateRate:P0} private Old Regime), within the ₹7.5L combined cap."),
                        ActionNeeded: "Check with HR/payroll if CTC restructuring into corporate NPS is available this tax year.",
                        ProofChecklist: "PRAN enrollment & payroll salary structure update.",
                        Caveat: caveat));
                }
            }
        }

        // 3. Sec. 123 (80C) headroom — Old Regime only
        var sec123Manual = input.Deductions.Where(d => d.Category == DeductionCategory.Sec123).Sum(d => d.EligibleAmount);
        var sec123Used = sec123Manual + (input.AutoIncludeEmployeePfInSec123 ? summary.EmployeePf : 0m);
        var sec123Gap = Math.Max(0m, limits.Sec123Max - sec123Used);
        if (sec123Gap > 0m)
        {
            var after = TaxEngine.Compare(WithAddedDeduction(input, DeductionCategory.Sec123, sec123Gap));
            var saving = NetSaving(current, after);
            suggestions.Add(new TaxSuggestion(
                RuleKey: "sec123-headroom",
                Title: string.Create(IndianFormat.Culture, $"Use remaining Sec. 123 (80C) headroom of ₹{sec123Gap:N0}"),
                RegimeApplicability: TaxRegime.Old,
                EstimatedTaxSaving: saving,
                CashOutlay: sec123Gap,
                LockIn: "3–15 years depending on instrument (ELSS 3 yrs, PPF 15 yrs, 5-yr FD)",
                Conditions: "Beneficial only if opting for the Old Tax Regime.",
                ActionNeeded: "Review planned EPF/PPF/ELSS/term-insurance/tuition contributions before 31 March.",
                ProofChecklist: "Investment receipts / PPF passbook / ELSS statement / life insurance premium receipts.",
                Caveat: saving == 0m
                    ? NoBenefitCaveat("Do not buy low-return products solely to save tax.")
                    : "Do not buy low-return products solely to save tax. Note: net saving shown compares cheaper regime before vs after."));
        }

        // 4. Sec. 124(3) Own additional NPS (80CCD(1B)) — Old Regime only
        var ownNpsUsed = input.Deductions.Where(d => d.Category == DeductionCategory.Sec124OwnNps).Sum(d => d.EligibleAmount);
        var ownNpsGap = Math.Max(0m, limits.Sec124OwnNpsOldMax - ownNpsUsed);
        if (ownNpsGap > 0m)
        {
            var after = TaxEngine.Compare(WithAddedDeduction(input, DeductionCategory.Sec124OwnNps, ownNpsGap));
            var saving = NetSaving(current, after);
            suggestions.Add(new TaxSuggestion(
                RuleKey: "sec124-own-nps",
                Title: string.Create(IndianFormat.Culture, $"Additional own NPS contribution up to ₹{ownNpsGap:N0} (Sec. 124(3))"),
                RegimeApplicability: TaxRegime.Old,
                EstimatedTaxSaving: saving,
                CashOutlay: ownNpsGap,
                LockIn: "Long-term (NPS Tier-I)",
                Conditions: "Available under Old Regime only (formerly 80CCD(1B)).",
                ActionNeeded: "Contribute to Tier-I NPS before 31 March if Old Regime beats New Regime.",
                ProofChecklist: "NPS Tier-I transaction receipt.",
                Caveat: saving == 0m
                    ? NoBenefitCaveat("Contributing here only makes sense if you expect Old Regime to become cheaper.")
                    : "Only worth considering if you are already choosing Old Regime and comfortable with NPS lock-in."));
        }

        // 5. Sec. 126 Self/Family Health Insurance — Old Regime only
        var self80d = input.Deductions.Where(d => d.Category == DeductionCategory.Sec126SelfFamily).ToList();
        var selfCap = self80d.Any(d => d.IsSenior) ? limits.Sec126SelfFamilySeniorMax : limits.Sec126SelfFamilyNormalMax;
        var selfGap = Math.Max(0m, selfCap - self80d.Sum(d => d.EligibleAmount));
        if (selfGap > 0m)
        {
            var after = TaxEngine.Compare(WithAddedDeduction(input, DeductionCategory.Sec126SelfFamily, selfGap));
            var saving = NetSaving(current, after);
            suggestions.Add(new TaxSuggestion(
                RuleKey: "sec126-self",
                Title: string.Create(IndianFormat.Culture, $"Sec. 126 (80D) self/family health-insurance cap headroom: ₹{selfGap:N0}"),
                RegimeApplicability: TaxRegime.Old,
                EstimatedTaxSaving: saving,
                CashOutlay: selfGap,
                LockIn: "None (annual cover)",
                Conditions: "Genuine health insurance premium or eligible preventive health check-up (non-cash payment for premiums).",
                ActionNeeded: "Log existing policy premiums paid during the year before buying anything new.",
                ProofChecklist: "Insurer tax certificate / payment receipt.",
                Caveat: saving == 0m
                    ? NoBenefitCaveat("Buy health insurance for protection, not tax saving.")
                    : "Old Regime only. Never buy unnecessary cover purely for a tax deduction."));
        }

        // 6. TDS / Advance-tax shortfall check
        var winner = current.RecommendedRegime == TaxRegime.New ? current.NewRegime : current.OldRegime;
        if (winner.TdsGap > 10_000m)
        {
            suggestions.Add(new TaxSuggestion(
                RuleKey: "tds-advance-tax-gap",
                Title: string.Create(IndianFormat.Culture, $"Projected tax shortfall of ₹{winner.TdsGap:N0} ({current.RecommendedRegime} Regime)"),
                RegimeApplicability: current.RecommendedRegime,
                EstimatedTaxSaving: 0m,
                CashOutlay: winner.TdsGap,
                LockIn: "None",
                Conditions: "Projected total tax exceeds recorded TDS/advance-tax payments by more than ₹10,000.",
                ActionNeeded: "Verify remaining monthly payroll TDS or check advance-tax installment deadlines on Planner.",
                ProofChecklist: "Payslips / Form 16 / AIS / Challan 280 receipts.",
                Caveat: "Interest for advance-tax shortfall may apply if non-salary income is not covered by TDS."));
        }

        // 7. Landlord PAN / Form 124 compliance
        var annualRent = current.HraMonthlyBreakdowns.Sum(m => m.RentPaid);
        if (annualRent > rule.Hra.LandlordPanAnnualThreshold &&
            input.RentPeriods.Any(r => r.MonthlyRent > 0m && !r.LandlordPanAvailable))
        {
            suggestions.Add(new TaxSuggestion(
                RuleKey: "hra-pan-compliance",
                Title: $"Complete Form 124 & landlord PAN readiness for HRA claim",
                RegimeApplicability: TaxRegime.Old,
                EstimatedTaxSaving: 0m,
                CashOutlay: 0m,
                LockIn: "None",
                Conditions: string.Create(IndianFormat.Culture, $"Annual rent exceeds ₹{rule.Hra.LandlordPanAnnualThreshold:N0}."),
                ActionNeeded: "Confirm landlord PAN availability, rent agreement, payment receipts, and landlord relationship (do not store PAN in this app).",
                ProofChecklist: "Rent agreement, bank payment proofs, landlord PAN readiness, Form 124.",
                Caveat: "Missing documentation can disallow HRA exemption during payroll TDS review."));
        }

        return suggestions
            .OrderByDescending(s => s.EstimatedTaxSaving)
            .ThenBy(s => s.CashOutlay)
            .ToList();
    }

    private static TaxCalculationInput WithAddedDeduction(TaxCalculationInput input, DeductionCategory category, decimal addedAmount)
    {
        var updated = new List<DeductionItem>(input.Deductions)
        {
            new(category, addedAmount, addedAmount, Note: "Suggestion delta")
        };
        return input with { Deductions = updated };
    }
}
