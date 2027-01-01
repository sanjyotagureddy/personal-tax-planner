using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tax;

public static class TaxEngine
{
    public static TaxComparisonResult Compare(TaxCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rule = input.RuleProfile;
        var summary = SalaryCalculator.SummarizePeriods(
            input.TaxYear,
            input.SalaryPeriods,
            rule,
            input.EmployerExcessAccretion);

        var sharedWarnings = new List<ValidationWarning>(summary.Warnings);

        if (rule.Status == RuleStatus.Draft)
        {
            sharedWarnings.Add(new ValidationWarning(
                "DraftRuleInUse",
                WarningSeverity.Info,
                $"Calculating with DRAFT rule profile '{rule.VersionId}'. Verify against official notifications before relying on final numbers."));
        }

        var (hraBreakdowns, totalHraExemption) = HraCalculator.CalculateMonthly(
            input.TaxYear,
            input.SalaryPeriods,
            input.RentPeriods,
            rule);

        // Step 1a: Consulting / business income (Sec. 58 presumptive or actual expenses)
        var receipts = input.ConsultingReceipts ?? [];
        var expenses = input.ConsultingExpenses ?? [];
        ConsultingCalculationResult? consultingSummary = null;
        if (receipts.Count > 0 || expenses.Count > 0)
        {
            consultingSummary = ConsultingCalculator.Calculate(
                input.TaxYear,
                receipts,
                expenses,
                input.ConsultingSettings ?? new ConsultingSettings(),
                rule);
            sharedWarnings.AddRange(consultingSummary.Warnings);
        }

        // Step 1b: Other income entries & capital gain lots
        var otherEntries = input.OtherIncomeEntries ?? [];
        var cgLots = input.CapitalGainLots ?? [];
        var activeSources = new IncomeSourcesSummary(
            HasSalary: input.SalaryPeriods.Count > 0,
            HasConsulting: receipts.Count > 0 || expenses.Count > 0,
            HasCapitalGains: cgLots.Any(l => l.SellDate.HasValue),
            HasOtherIncome: otherEntries.Count > 0 || input.OtherTaxableIncome > 0m);

        // Check Landlord PAN compliance reminder if annual rent exceeds threshold
        var annualRent = hraBreakdowns.Sum(m => m.RentPaid);
        var hasMissingPan = annualRent > rule.Hra.LandlordPanAnnualThreshold &&
            input.RentPeriods.Any(r => r.MonthlyRent > 0 && !r.LandlordPanAvailable);
        if (hasMissingPan)
        {
            sharedWarnings.Add(new ValidationWarning(
                "LandlordPanMissing",
                WarningSeverity.Info,
                string.Create(IndianFormat.Culture, $"Annual rent (₹{annualRent:N0}) exceeds ₹{rule.Hra.LandlordPanAnnualThreshold:N0}. Ensure landlord PAN and relationship details are ready for {rule.Hra.FormCitation}.")));
        }

        var bonusTotal = input.BonusItems?.Sum(b => b.Amount) ?? 0m;
        var totalTdsCredited = input.TdsPaid
            + (consultingSummary?.TotalTdsDeducted ?? 0m)
            + otherEntries.Sum(e => Math.Max(0m, e.TdsDeducted));

        var cgSummary = cgLots.Count > 0
            ? CapitalGainsCalculator.Calculate(cgLots, input.BroughtForwardShortTermLoss, input.BroughtForwardLongTermLoss, rule)
            : null;
        if (cgSummary is not null)
        {
            sharedWarnings.AddRange(cgSummary.Warnings);
        }

        var newResult = CalculateRegime(
            TaxRegime.New, rule.NewRegime, input, summary, consultingSummary, cgSummary, bonusTotal, 0m, totalTdsCredited, sharedWarnings);
        var oldResult = CalculateRegime(
            TaxRegime.Old, rule.OldRegime, input, summary, consultingSummary, cgSummary, bonusTotal, totalHraExemption, totalTdsCredited, sharedWarnings);

        var recommended = newResult.TotalTaxRounded <= oldResult.TotalTaxRounded ? TaxRegime.New : TaxRegime.Old;
        var savings = Math.Abs(newResult.TotalTaxRounded - oldResult.TotalTaxRounded);

        return new TaxComparisonResult(
            input.TaxYear,
            rule.VersionId,
            rule.Status,
            activeSources,
            summary,
            hraBreakdowns,
            newResult,
            oldResult,
            recommended,
            savings,
            sharedWarnings,
            consultingSummary,
            cgSummary);
    }

    public static (decimal BreakEvenMonthlyRent, TaxComparisonResult ComparisonAtBreakEven)? SolveBreakEvenMonthlyRent(
        TaxCalculationInput baseInput,
        string city)
    {
        if (baseInput.SalaryPeriods.Count == 0)
            return null;

        var taxYear = TaxYear.Parse(baseInput.TaxYear);
        var start = taxYear.StartDate;
        var end = taxYear.EndDate;

        TaxComparisonResult Eval(decimal monthlyRent)
        {
            var modified = baseInput with
            {
                RentPeriods = [new RentPeriod(start, end, city, monthlyRent)]
            };
            return Compare(modified);
        }

        var (_, thresholdRent) = HraCalculator.CalculateThresholdRent(
            baseInput.TaxYear, baseInput.SalaryPeriods, city, baseInput.RuleProfile);

        var zero = Eval(0m);
        if (zero.OldRegime.TotalTaxRounded <= zero.NewRegime.TotalTaxRounded)
            return (0m, zero);

        var maxRent = Math.Ceiling(thresholdRent) + 100m;
        var atMax = Eval(maxRent);
        if (atMax.OldRegime.TotalTaxRounded > atMax.NewRegime.TotalTaxRounded)
            return null; // Old regime never beats New even at maximum HRA

        var lo = 0m;
        var hi = maxRent;
        while (hi - lo > 1m)
        {
            var mid = Math.Floor((lo + hi) / 2m);
            var res = Eval(mid);
            if (res.OldRegime.TotalTaxRounded <= res.NewRegime.TotalTaxRounded)
                hi = mid;
            else
                lo = mid;
        }

        return (hi, Eval(hi));
    }

    private static RegimeTaxResult CalculateRegime(
        TaxRegime regime,
        RegimeRuleConfig config,
        TaxCalculationInput input,
        SalarySummary summary,
        ConsultingCalculationResult? consulting,
        CapitalGainsSummary? cgSummary,
        decimal bonusIncome,
        decimal rawHraExemption,
        decimal totalTdsCredited,
        List<ValidationWarning> sharedWarnings)
    {
        var rule = input.RuleProfile;
        var cgRule = rule.CapitalGains ?? DefaultCapitalGainsRules();
        var trace = new List<TraceNode>();
        var warnings = new List<ValidationWarning>(sharedWarnings);
        if (regime == TaxRegime.Old && input.IsResident && input.AgeBracket != AgeBracket.Under60)
        {
            var exemption = input.AgeBracket == AgeBracket.SuperSenior80Plus ? 500_000m : 300_000m;
            config = config with
            {
                Slabs = [new TaxSlab(0m, exemption, 0m), .. config.Slabs
                    .Where(s => s.Rate > 0m && (s.To is null || s.To > exemption))
                    .Select(s => s with { From = Math.Max(s.From, exemption) })],
            };
        }

        // ── Step 1: Compute each income head ───────────────────────────────────────────
        var employerNpsSalary = summary.EmployerNps;
        var grossIncludingEmployerNps = summary.BaseSalaryGross + bonusIncome + employerNpsSalary;
        var perquisiteExcess = summary.EmployerContributionExcess;
        var perquisiteAccretion = perquisiteExcess > 0m ? input.EmployerExcessAccretion : 0m;
        var totalGross = grossIncludingEmployerNps + perquisiteExcess + perquisiteAccretion;

        trace.Add(new TraceNode(
            "Gross Salary & Perquisites",
            "Base Gross + Bonus + Employer NPS + Perquisite Excess + Accretion",
            string.Create(IndianFormat.Culture, $"₹{summary.BaseSalaryGross:N0} + ₹{bonusIncome:N0} + ₹{employerNpsSalary:N0} + ₹{perquisiteExcess:N0} + ₹{perquisiteAccretion:N0}"),
            null,
            null,
            totalGross));

        var hraExemption = config.AllowsHra ? rawHraExemption : 0m;
        if (config.AllowsHra)
        {
            trace.Add(new TraceNode(
                "HRA Exemption",
                "Sum of monthly min(Actual HRA, City% of Basic+DA, Rent − 10% of Basic+DA)",
                $"{input.RentPeriods.Count} rent period(s)",
                string.Create(IndianFormat.Culture, $"{rule.Hra.MetroRate:P0} metro / {rule.Hra.NonMetroRate:P0} non-metro"),
                rule.Hra.Citation,
                hraExemption));
        }

        var stdDed = Math.Min(config.StandardDeduction, Math.Max(0m, totalGross - hraExemption));
        trace.Add(new TraceNode(
            "Standard Deduction",
            "min(Rule Limit, Gross − Exemptions)",
            string.Create(IndianFormat.Culture, $"Limit ₹{config.StandardDeduction:N0}"),
            string.Create(IndianFormat.Culture, $"₹{config.StandardDeduction:N0}"),
            regime == TaxRegime.New ? "New Regime Std. Deduction" : "Old Regime Std. Deduction",
            stdDed));

        var ptDed = config.AllowsProfessionalTax ? summary.ProfessionalTaxAnnual : 0m;
        if (config.AllowsProfessionalTax && ptDed > 0m)
        {
            trace.Add(new TraceNode(
                "Professional Tax Deduction",
                "Allowed under Old Regime only",
                string.Create(IndianFormat.Culture, $"₹{summary.ProfessionalTaxAnnual:N0}"),
                null,
                "Old Regime only",
                ptDed));
        }

        var taxableBeforeDeductions = Math.Max(0m, totalGross - hraExemption - stdDed - ptDed);
        trace.Add(new TraceNode(
            "Income Chargeable Under Salaries",
            "Gross − HRA Exemption − Standard Deduction − PT",
            string.Create(IndianFormat.Culture, $"₹{totalGross:N0} − ₹{hraExemption:N0} − ₹{stdDed:N0} − ₹{ptDed:N0}"),
            null,
            null,
            taxableBeforeDeductions));

        var consultingProfit = consulting?.TaxableProfitUsed ?? 0m;
        if (consultingProfit > 0m)
        {
            trace.Add(new TraceNode(
                "Consulting / Business Income",
                consulting!.SelectedMethod == ConsultingMethod.PresumptiveSec58 ? "Presumptive (Sec. 58)" : "Actual Expenses",
                string.Create(IndianFormat.Culture, $"Gross receipts ₹{consulting.GrossReceipts:N0}"),
                null,
                rule.Presumptive?.Citation,
                consultingProfit));
        }

        var otherEntries = input.OtherIncomeEntries ?? [];
        var dividendIncome = otherEntries.Where(e => e.Type == OtherIncomeType.Dividend).Sum(e => Math.Max(0m, e.Amount));
        var otherEntriesTotal = otherEntries.Where(e => e.Type != OtherIncomeType.HouseProperty)
            .Sum(e => Math.Max(0m, e.Amount));
        var properties = otherEntries.Where(e => e.Type == OtherIncomeType.HouseProperty)
            .Select(e => HousePropertyCalculator.Calculate(e.Amount, e.HouseProperty
                ?? throw new ArgumentException("House-property income requires property inputs.")))
            .ToList();
        var housePropertyIncome = properties.Sum(p => p.Income);
        var allowedHousePropertyIncome = regime == TaxRegime.New
            ? Math.Max(0m, housePropertyIncome)
            : Math.Max(-200_000m, housePropertyIncome);
        if (properties.Count > 0)
        {
            trace.Add(new TraceNode(
                "Income from House Property",
                "(Gross annual value - municipal taxes) - 30% standard deduction - loan interest, at ownership share",
                $"{properties.Count} let-out property entry/entries",
                regime == TaxRegime.Old ? "Cross-head loss set-off limited to 200,000" : "No cross-head loss set-off",
                "House-property income; verify draft tax-year rules",
                housePropertyIncome, allowedHousePropertyIncome));
            if (housePropertyIncome < allowedHousePropertyIncome)
                warnings.Add(new ValidationWarning("HousePropertyLossNotSetOff", WarningSeverity.Info,
                    "House-property loss exceeds the cross-head set-off allowed in this regime. Carry-forward losses are not tracked; confirm the treatment with your CA."));
        }

        // ── Step 2: Classify capital gains and set off losses ──────────────────────────
        var slabCapitalGains = cgSummary?.SlabRateGains ?? 0m;
        var netStcgEquity = cgSummary?.NetStcgEquity ?? 0m;
        var netLtcgEquity = cgSummary?.NetLtcgEquityBeforeExemption ?? 0m;
        var netOtherLtcg = cgSummary?.OtherLtcgGains ?? 0m;

        var totalOtherSlabIncome = input.OtherTaxableIncome + otherEntriesTotal + slabCapitalGains
            + allowedHousePropertyIncome;

        // ── Step 3: Apply deductions to slab-rate income only ──────────────────────────
        var deductionLines = new List<DeductionLine>();
        var limits = rule.DeductionLimits;

        var sec123Manual = input.Deductions
            .Where(d => d.Category == DeductionCategory.Sec123)
            .Sum(d => d.EligibleAmount);
        var sec123Claimed = sec123Manual + (input.AutoIncludeEmployeePfInSec123 ? summary.EmployeePf : 0m);
        if (sec123Claimed > 0m)
        {
            var allowed = config.AllowsSec123 ? Math.Min(sec123Claimed, limits.Sec123Max) : 0m;
            var note = !config.AllowsSec123
                ? "Not available in New Regime"
                : input.AutoIncludeEmployeePfInSec123 && summary.EmployeePf > 0m
                    ? string.Create(IndianFormat.Culture, $"Includes Employee PF ₹{summary.EmployeePf:N0}")
                    : null;
            deductionLines.Add(new DeductionLine(DeductionCategory.Sec123, "Sec. 123 (formerly 80C)", sec123Claimed, allowed, limits.Sec123Max, note));
        }

        var employerNpsDeductionClaim = input.Deductions
            .Where(d => d.Category == DeductionCategory.Sec124EmployerNps)
            .Sum(d => d.EligibleAmount);
        var effectiveEmployerNps = employerNpsSalary > 0m ? employerNpsSalary : employerNpsDeductionClaim;
        if (effectiveEmployerNps > 0m && config.AllowsSec124EmployerNps)
        {
            var npsRate = regime == TaxRegime.New
                ? limits.Sec124EmployerNpsNewRate
                : (input.IsGovernmentEmployer ? limits.Sec124EmployerNpsOldGovtRate : limits.Sec124EmployerNpsOldPrivateRate);
            var npsCap = RoundingHelper.RoundRupee(summary.Basic * npsRate);
            var allowed = Math.Min(effectiveEmployerNps, npsCap);
            deductionLines.Add(new DeductionLine(
                DeductionCategory.Sec124EmployerNps,
                "Sec. 124(1) Employer NPS (formerly 80CCD(2))",
                effectiveEmployerNps,
                allowed,
                npsCap,
                string.Create(IndianFormat.Culture, $"Capped at {npsRate:P0} of Basic + DA")));
        }

        var ownNpsClaim = input.Deductions
            .Where(d => d.Category == DeductionCategory.Sec124OwnNps)
            .Sum(d => d.EligibleAmount);
        if (ownNpsClaim > 0m)
        {
            var allowed = config.AllowsSec124OwnNps ? Math.Min(ownNpsClaim, limits.Sec124OwnNpsOldMax) : 0m;
            deductionLines.Add(new DeductionLine(
                DeductionCategory.Sec124OwnNps,
                "Sec. 124(3) Own NPS (formerly 80CCD(1B))",
                ownNpsClaim,
                allowed,
                limits.Sec124OwnNpsOldMax,
                config.AllowsSec124OwnNps ? null : "Old Regime only"));
        }

        var selfHealth = input.Deductions.Where(d => d.Category == DeductionCategory.Sec126SelfFamily).ToList();
        if (selfHealth.Count > 0)
        {
            var claimed = selfHealth.Sum(d => d.EligibleAmount);
            var cap = selfHealth.Any(d => d.IsSenior) ? limits.Sec126SelfFamilySeniorMax : limits.Sec126SelfFamilyNormalMax;
            var allowed = config.AllowsSec126 ? Math.Min(claimed, cap) : 0m;
            deductionLines.Add(new DeductionLine(DeductionCategory.Sec126SelfFamily, "Sec. 126 Self & Family (80D)", claimed, allowed, cap, config.AllowsSec126 ? null : "Old Regime only"));
        }

        var parentHealth = input.Deductions.Where(d => d.Category == DeductionCategory.Sec126Parents).ToList();
        if (parentHealth.Count > 0)
        {
            var claimed = parentHealth.Sum(d => d.EligibleAmount);
            var cap = parentHealth.Any(d => d.IsSenior) ? limits.Sec126ParentsSeniorMax : limits.Sec126ParentsNormalMax;
            var allowed = config.AllowsSec126 ? Math.Min(claimed, cap) : 0m;
            deductionLines.Add(new DeductionLine(DeductionCategory.Sec126Parents, "Sec. 126 Parents (80D)", claimed, allowed, cap, config.AllowsSec126 ? null : "Old Regime only"));
        }

        var sec133Claim = input.Deductions.Where(d => d.Category == DeductionCategory.Sec133).Sum(d => d.EligibleAmount);
        if (sec133Claim > 0m)
        {
            var allowed = config.AllowsSec133 ? sec133Claim : 0m;
            deductionLines.Add(new DeductionLine(DeductionCategory.Sec133, "Sec. 133 Donations (formerly 80G)", sec133Claim, allowed, null, config.AllowsSec133 ? "Eligible amount entered" : "Old Regime only"));
        }

        var homeLoanClaim = input.Deductions.Where(d => d.Category == DeductionCategory.HomeLoanInterest).Sum(d => d.EligibleAmount);
        if (homeLoanClaim > 0m)
        {
            var allowed = config.AllowsHomeLoanSelfOccupied ? Math.Min(homeLoanClaim, limits.HomeLoanSelfOccupiedOldMax) : 0m;
            deductionLines.Add(new DeductionLine(DeductionCategory.HomeLoanInterest, "Home-loan Interest (Self-occupied)", homeLoanClaim, allowed, limits.HomeLoanSelfOccupiedOldMax, config.AllowsHomeLoanSelfOccupied ? null : "Old Regime only"));
        }

        var otherClaim = input.Deductions.Where(d => d.Category == DeductionCategory.Other).Sum(d => d.EligibleAmount);
        if (otherClaim > 0m)
        {
            var allowed = regime == TaxRegime.Old ? otherClaim : 0m;
            deductionLines.Add(new DeductionLine(DeductionCategory.Other, "Other Deductions", otherClaim, allowed, null, regime == TaxRegime.Old ? null : "Old Regime only"));
        }

        // M3.4: Savings-account interest deduction up to ₹10,000 (Old Regime only)
        var savingsInterest = otherEntries.Where(e => e.Type == OtherIncomeType.SavingsInterest).Sum(e => Math.Max(0m, e.Amount));
        if (savingsInterest > 0m)
        {
            var allowed = regime == TaxRegime.Old ? Math.Min(savingsInterest, CapitalGainsCalculator.SavingsInterestOldMax) : 0m;
            deductionLines.Add(new DeductionLine(
                DeductionCategory.Other,
                "Savings Interest Deduction (up to ₹10,000)",
                savingsInterest,
                allowed,
                CapitalGainsCalculator.SavingsInterestOldMax,
                regime == TaxRegime.Old ? "Old Regime only (formerly Sec. 80TTA)" : "Old Regime only"));
        }

        var totalDeductions = deductionLines.Sum(d => d.Allowed);
        var slabTaxableRaw = Math.Max(0m, taxableBeforeDeductions + consultingProfit + totalOtherSlabIncome - totalDeductions);

        // ── Step 4: Apply unused basic exemption against special-rate gains (residents) ─
        var taxableStcgEquity = netStcgEquity;
        var taxableOtherLtcg = netOtherLtcg;
        var taxableLtcgEquity = Math.Max(0m, netLtcgEquity - cgRule.LtcgEquityAnnualExemption);
        decimal basicExemptionUsed = 0m;
        if (input.IsResident && (taxableStcgEquity > 0m || taxableOtherLtcg > 0m || taxableLtcgEquity > 0m))
        {
            var basicExemptionLimit = config.Slabs.FirstOrDefault(s => s.Rate == 0m)?.To ?? 0m;
            var unusedBasic = Math.Max(0m, basicExemptionLimit - slabTaxableRaw);
            if (unusedBasic > 0m)
            {
                var usedOnStcg = Math.Min(unusedBasic, taxableStcgEquity);
                taxableStcgEquity -= usedOnStcg;
                var rem = unusedBasic - usedOnStcg;
                var usedOnOtherLtcg = Math.Min(rem, taxableOtherLtcg);
                taxableOtherLtcg -= usedOnOtherLtcg;
                var usedOnLtcg = Math.Min(rem - usedOnOtherLtcg, taxableLtcgEquity);
                taxableLtcgEquity -= usedOnLtcg;
                basicExemptionUsed = usedOnStcg + usedOnOtherLtcg + usedOnLtcg;
            }
        }

        var taxableRaw = slabTaxableRaw + taxableStcgEquity + taxableOtherLtcg + taxableLtcgEquity;
        var taxableRounded = rule.RoundingPolicy.RoundTaxableIncome
            ? RoundingHelper.ApplySec516(taxableRaw, rule.RoundingPolicy)
            : taxableRaw;
        var slabTaxableRounded = rule.RoundingPolicy.RoundTaxableIncome
            ? RoundingHelper.ApplySec516(slabTaxableRaw, rule.RoundingPolicy)
            : slabTaxableRaw;

        trace.Add(new TraceNode(
            "Total Taxable Income",
            "Salary + Consulting + Other − Deductions + Special-Rate Gains",
            string.Create(IndianFormat.Culture, $"₹{taxableBeforeDeductions:N0} + ₹{consultingProfit:N0} + ₹{totalOtherSlabIncome:N0} − ₹{totalDeductions:N0}"),
            null,
            rule.RoundingPolicy.Enabled ? rule.RoundingPolicy.Citation : null,
            taxableRaw,
            taxableRounded));

        // ── Step 5: Tax slab income and special-rate income separately ─────────────────
        var (slabLines, slabTax) = ComputeSlabTax(slabTaxableRounded, config.Slabs);
        var stcgTax = taxableStcgEquity * cgRule.StcgEquityRate;
        var otherLtcgTax = taxableOtherLtcg * cgRule.LtcgEquityRate;
        var ltcgTax = taxableLtcgEquity * cgRule.LtcgEquityRate;
        var specialRateTax = stcgTax + otherLtcgTax + ltcgTax;

        trace.Add(new TraceNode(
            "Slab Tax",
            "Sum of slab slice × slab rate on rounded slab TI",
            string.Create(IndianFormat.Culture, $"Slab TI ₹{slabTaxableRounded:N0}"),
            null,
            $"{regime} Regime slabs ({rule.TaxYear})",
            slabTax));

        if (specialRateTax > 0m)
        {
            trace.Add(new TraceNode(
                "Special-Rate Capital Gains Tax",
                string.Create(IndianFormat.Culture, $"STCG × {cgRule.StcgEquityRate:P0} + Other LTCG × {cgRule.LtcgEquityRate:P1} + Equity LTCG (above ₹{cgRule.LtcgEquityAnnualExemption:N0}) × {cgRule.LtcgEquityRate:P1}"),
                string.Create(IndianFormat.Culture, $"STCG ₹{taxableStcgEquity:N0}, Other LTCG ₹{taxableOtherLtcg:N0}, Equity LTCG ₹{taxableLtcgEquity:N0}"),
                null,
                $"{cgRule.StcgEquityCitation} / {cgRule.LtcgEquityCitation}",
                specialRateTax));
        }

        // ── Step 6: Test rebate eligibility on TOTAL income, apply to slab tax only ────
        decimal rebate = 0m;
        decimal rebateMr = 0m;
        if (taxableRounded <= config.Rebate.MaxTaxableIncome)
        {
            rebate = Math.Min(slabTax, config.Rebate.MaxRebate);
        }
        else if (config.Rebate.HasMarginalRelief)
        {
            var excessIncome = taxableRounded - config.Rebate.MaxTaxableIncome;
            if (slabTax > excessIncome)
                rebateMr = slabTax - excessIncome;
        }

        var taxAfterRebate = slabTax - rebate - rebateMr;
        var taxBeforeSurcharge = taxAfterRebate + specialRateTax;
        if (rebate > 0m || rebateMr > 0m)
        {
            trace.Add(new TraceNode(
                rebate > 0m ? "Tax Rebate" : "Rebate Marginal Relief",
                rebate > 0m
                    ? string.Create(IndianFormat.Culture, $"min(Slab Tax, ₹{config.Rebate.MaxRebate:N0}) for TI ≤ ₹{config.Rebate.MaxTaxableIncome:N0}")
                    : string.Create(IndianFormat.Culture, $"Slab Tax − (TI − ₹{config.Rebate.MaxTaxableIncome:N0})"),
                string.Create(IndianFormat.Culture, $"Slab ₹{slabTax:N2}"),
                string.Create(IndianFormat.Culture, $"₹{config.Rebate.MaxRebate:N0}"),
                cgRule.RebateCitation,
                rebate > 0m ? rebate : rebateMr));
        }

        // ── Step 7: Surcharge (15% cap on dividend & equity gains), MR, then cess ──────
        decimal surchargeRate = 0m;
        decimal surcharge = 0m;
        decimal surchargeMr = 0m;
        var specialRateIncome = taxableStcgEquity + taxableOtherLtcg + taxableLtcgEquity;
        var cappedDividendIncome = Math.Min(dividendIncome, slabTaxableRounded);
        var ordinaryIncome = Math.Max(0m, slabTaxableRounded - cappedDividendIncome);
        var matchedTier = config.SurchargeTiers
            .OrderByDescending(t => t.Threshold)
            .FirstOrDefault(t => (t.Rate > cgRule.SpecialRateSurchargeCap ? ordinaryIncome : taxableRounded) > t.Threshold);

        if (matchedTier is not null)
        {
            surchargeRate = matchedTier.Rate;
            var dividendTaxShare = (dividendIncome > 0m && slabTaxableRounded > 0m)
                ? taxAfterRebate * Math.Min(1m, dividendIncome / slabTaxableRounded)
                : 0m;
            var cappedPortionTax = specialRateTax + dividendTaxShare;
            var uncappedPortionTax = Math.Max(0m, taxBeforeSurcharge - cappedPortionTax);
            var effectiveCappedRate = Math.Min(surchargeRate, cgRule.SpecialRateSurchargeCap);

            surcharge = (cappedPortionTax * effectiveCappedRate) + (uncappedPortionTax * surchargeRate);

            var incomeForTier = surchargeRate > cgRule.SpecialRateSurchargeCap ? ordinaryIncome : taxableRounded;
            var excessIncome = incomeForTier - matchedTier.Threshold;
            // Retain special-rate income at the threshold; remove the excess from ordinary income first.
            var ordinaryAtThreshold = Math.Max(0m, ordinaryIncome - excessIncome);
            var remainingReduction = Math.Max(0m, excessIncome - ordinaryIncome);
            var dividendAtThreshold = Math.Max(0m, cappedDividendIncome - remainingReduction);
            var specialAtThreshold = Math.Max(0m, specialRateIncome - Math.Max(0m, remainingReduction - cappedDividendIncome));
            var specialTaxAtThreshold = specialRateIncome > 0m
                ? specialRateTax * specialAtThreshold / specialRateIncome : 0m;
            var slabAtThreshold = ordinaryAtThreshold + dividendAtThreshold;
            var (_, taxAtThreshold) = ComputeSlabTax(slabAtThreshold, config.Slabs);
            var dividendTaxAtThreshold = slabAtThreshold > 0m
                ? taxAtThreshold * dividendAtThreshold / slabAtThreshold : 0m;
            var totalAtThreshold = taxAtThreshold + specialTaxAtThreshold
                + (taxAtThreshold - dividendTaxAtThreshold) * matchedTier.PreviousRate
                + (dividendTaxAtThreshold + specialTaxAtThreshold) * Math.Min(matchedTier.PreviousRate, cgRule.SpecialRateSurchargeCap);
            var maxAllowedWithMr = totalAtThreshold + excessIncome;
            if (taxBeforeSurcharge + surcharge > maxAllowedWithMr)
                surchargeMr = (taxBeforeSurcharge + surcharge) - maxAllowedWithMr;

            trace.Add(new TraceNode(
                "Surcharge",
                surchargeRate > cgRule.SpecialRateSurchargeCap && cappedPortionTax > 0m
                    ? string.Create(IndianFormat.Culture, $"15% cap on specified capital gains/dividend + {surchargeRate:P0} on remaining")
                    : string.Create(IndianFormat.Culture, $"Tax after rebate × {surchargeRate:P0}"),
                string.Create(IndianFormat.Culture, $"₹{taxBeforeSurcharge:N2}"),
                string.Create(IndianFormat.Culture, $"{(surchargeRate > cgRule.SpecialRateSurchargeCap ? "TI excluding specified gains/dividends" : "TI")} > ₹{matchedTier.Threshold:N0}"),
                surchargeRate > cgRule.SpecialRateSurchargeCap && cappedPortionTax > 0m ? cgRule.SurchargeCapCitation : null,
                surcharge));

            if (surchargeMr > 0m)
            {
                trace.Add(new TraceNode(
                    "Surcharge Marginal Relief",
                    "(Tax + Surcharge) − (Tax at threshold + Excess over threshold)",
                    string.Create(IndianFormat.Culture, $"Threshold ₹{matchedTier.Threshold:N0}, Excess ₹{excessIncome:N0}"),
                    null,
                    null,
                    surchargeMr));
            }
        }

        var taxBeforeCess = taxBeforeSurcharge + surcharge - surchargeMr;
        var cess = taxBeforeCess * rule.CessRate;
        var totalTaxRaw = taxBeforeCess + cess;
        var totalTaxRounded = rule.RoundingPolicy.RoundFinalTax
            ? RoundingHelper.ApplySec516(totalTaxRaw, rule.RoundingPolicy)
            : totalTaxRaw;

        trace.Add(new TraceNode(
            "Health & Education Cess",
            string.Create(IndianFormat.Culture, $"Tax before cess × {rule.CessRate:P0}"),
            string.Create(IndianFormat.Culture, $"₹{taxBeforeCess:N2} × {rule.CessRate:P0}"),
            null,
            null,
            cess));

        trace.Add(new TraceNode(
            "Total Tax Payable",
            "Tax before cess + Cess, rounded per Sec. 516",
            string.Create(IndianFormat.Culture, $"₹{taxBeforeCess:N2} + ₹{cess:N2}"),
            null,
            rule.RoundingPolicy.Enabled ? rule.RoundingPolicy.Citation : null,
            totalTaxRaw,
            totalTaxRounded));

        var effectiveBase = summary.BaseSalaryGross + bonusIncome + consultingProfit + totalOtherSlabIncome + taxableStcgEquity + taxableOtherLtcg + taxableLtcgEquity;
        var effectiveRate = effectiveBase > 0m ? totalTaxRounded / effectiveBase : 0m;
        var consultingCash = consulting is null ? 0m : consulting.GrossReceipts - consulting.TotalExpenses;
        var realizedGains = cgSummary?.ClassifiedLots
            .Where(l => l.Lot.SellDate.HasValue).Sum(l => l.Lot.SaleValue - l.Lot.BuyCost - l.Lot.TransferExpenses) ?? 0m;
        var annualTakeHome = (summary.BaseSalaryGross + bonusIncome + consultingCash + otherEntriesTotal
            + input.OtherTaxableIncome + realizedGains
            + properties.Sum(p => p.CashIncome))
            - summary.EmployeePf
            - summary.ProfessionalTaxAnnual
            - input.OtherPayrollDeductionsAnnual
            - totalTaxRounded;
        var monthlyTakeHome = annualTakeHome / 12m;
        var tdsGap = totalTaxRounded - totalTdsCredited;

        return new RegimeTaxResult(
            Regime: regime,
            GrossSalary: summary.BaseSalaryGross + bonusIncome,
            BonusIncome: bonusIncome,
            EmployerPerquisiteExcess: perquisiteExcess,
            EmployerPerquisiteAccretion: perquisiteAccretion,
            HraExemption: hraExemption,
            StandardDeduction: stdDed,
            ProfessionalTaxDeduction: ptDed,
            TaxableBeforeDeductions: taxableBeforeDeductions,
            DeductionLines: deductionLines,
            TotalDeductions: totalDeductions,
            OtherTaxableIncome: totalOtherSlabIncome,
            TaxableIncomeRaw: taxableRaw,
            TaxableIncomeRounded: taxableRounded,
            SlabLines: slabLines,
            SlabTax: slabTax,
            Rebate: rebate,
            RebateMarginalRelief: rebateMr,
            TaxAfterRebate: taxAfterRebate,
            SurchargeRate: surchargeRate,
            Surcharge: surcharge,
            SurchargeMarginalRelief: surchargeMr,
            TaxBeforeCess: taxBeforeCess,
            Cess: cess,
            TotalTaxRaw: totalTaxRaw,
            TotalTaxRounded: totalTaxRounded,
            EffectiveTaxRate: effectiveRate,
            AnnualTakeHome: RoundingHelper.RoundRupee(annualTakeHome),
            MonthlyTakeHome: RoundingHelper.RoundRupee(monthlyTakeHome),
            TdsPaid: totalTdsCredited,
            TdsGap: tdsGap,
            Trace: trace,
            Warnings: warnings,
            ConsultingTaxableIncome: consultingProfit,
            DividendIncome: dividendIncome,
            SpecialRateStcgEquity: taxableStcgEquity,
            SpecialRateLtcgEquity: taxableLtcgEquity,
            SpecialRateTax: specialRateTax,
            BasicExemptionUsedOnSpecialGains: basicExemptionUsed,
            SpecialRateOtherLtcg: taxableOtherLtcg,
            SlabRateCapitalGains: slabCapitalGains);
    }

    public static (List<SlabLine> Lines, decimal TotalTax) ComputeSlabTax(decimal taxableIncome, IReadOnlyList<TaxSlab> slabs)
    {
        var lines = new List<SlabLine>(slabs.Count);
        decimal total = 0m;
        foreach (var slab in slabs)
        {
            if (taxableIncome <= slab.From)
            {
                lines.Add(new SlabLine(slab.From, slab.To, slab.Rate, 0m, 0m));
                continue;
            }
            var ceiling = slab.To ?? taxableIncome;
            var slice = Math.Min(taxableIncome, ceiling) - slab.From;
            var tax = slice * slab.Rate;
            total += tax;
            lines.Add(new SlabLine(slab.From, slab.To, slab.Rate, slice, tax));
        }
        return (lines, total);
    }

    private static CapitalGainsRuleConfig DefaultCapitalGainsRules() => new(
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
