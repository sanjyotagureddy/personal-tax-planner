using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Planning;

public sealed record OptimisationIdea(
    string Key,
    string Title,
    decimal TaxSaved,
    decimal CashNeeded,
    string LockIn,
    string Conditions,
    string Detail);

public sealed record SalaryVsConsultingComparison(
    decimal SalariedAnnualCtc,
    decimal SalariedNetTakeHome,
    decimal SalariedTax,
    decimal SalariedEmployerPf,
    decimal SalariedGratuity,
    decimal ConsultingAnnualContract,
    decimal ConsultingTaxableProfit,
    decimal ConsultingTax,
    decimal ConsultingInsuranceCost,
    decimal ConsultingNetAfterBenefits,
    decimal AdvantageConsulting);

/// <summary>
/// Cross-income optimisation recommendations (Old vs New, Sec. 58 vs Actual Expenses,
/// unused ₹1.25L LTCG exemption, tax-loss harvesting, and Salaried vs Consulting comparator).
/// </summary>
public static class OptimisationEngine
{
    public static List<OptimisationIdea> Generate(TaxCalculationInput input, TaxComparisonResult current)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(current);

        var ideas = new List<OptimisationIdea>();
        var rule = input.RuleProfile;
        var cg = rule.CapitalGains ?? CapitalGainsCalculator.DefaultRules();

        // M5.1 Old vs New across all income
        if (current.AnnualSavings > 0m)
        {
            var other = current.RecommendedRegime == TaxRegime.New ? TaxRegime.Old : TaxRegime.New;
            ideas.Add(new OptimisationIdea(
                "all-income-regime",
                $"Choose {current.RecommendedRegime} Regime over {other} across all income",
                current.AnnualSavings,
                0m,
                "None",
                current.ActiveSources.HasConsulting
                    ? "Includes consulting income: check Form 10-IEA one-time switch-back restriction before opting out."
                    : "Applies to combined salary, consulting, capital gains, and other income.",
                $"Saves {current.AnnualSavings:N0} vs {other} Regime on {current.ActiveSources.BadgeLabel}."));
        }

        // M5.2 Sec. 58 (44ADA) vs Actual Expenses
        if (current.ConsultingSummary is { GrossReceipts: > 0m, IsPresumptiveEligible: true } cs)
        {
            var altMethod = cs.SelectedMethod == ConsultingMethod.PresumptiveSec58
                ? ConsultingMethod.ActualExpenses
                : ConsultingMethod.PresumptiveSec58;
            var altInput = input with
            {
                ConsultingSettings = (input.ConsultingSettings ?? new ConsultingSettings()) with { Method = altMethod }
            };
            var altCmp = TaxEngine.Compare(altInput);
            var curBest = Math.Min(current.NewRegime.TotalTaxRounded, current.OldRegime.TotalTaxRounded);
            var altBest = Math.Min(altCmp.NewRegime.TotalTaxRounded, altCmp.OldRegime.TotalTaxRounded);
            var saving = curBest - altBest;
            if (saving > 0m)
            {
                ideas.Add(new OptimisationIdea(
                    "consulting-method",
                    altMethod == ConsultingMethod.ActualExpenses
                        ? "Switch consulting profit from Sec. 58 to Actual Expenses"
                        : "Switch consulting profit from Actual Expenses to Sec. 58 (50%)",
                    saving,
                    0m,
                    "None",
                    altMethod == ConsultingMethod.ActualExpenses
                        ? "Requires maintaining books of account and tax audit if profit is below 50% and income exceeds basic exemption."
                        : "No books/audit needed while gross receipts stay within the presumptive limit.",
                    $"Reduces taxable consulting profit and saves ₹{saving:N0} in tax."));
            }
        }

        // M5.4 Unused ₹1.25L equity LTCG exemption before 31 March
        var lots = input.CapitalGainLots ?? [];
        if (lots.Count > 0)
        {
            var cgSummary = CapitalGainsCalculator.Calculate(lots, input.BroughtForwardShortTermLoss, input.BroughtForwardLongTermLoss, rule);
            var unusedExempt = Math.Max(0m, cg.LtcgEquityAnnualExemption - cgSummary.LtcgExemptionApplied);
            if (unusedExempt > 1_000m)
            {
                var taxSaved = RoundingHelper.RoundRupee(unusedExempt * cg.LtcgEquityRate * (1m + rule.CessRate));
                ideas.Add(new OptimisationIdea(
                    "ltcg-harvest",
                    string.Create(IndianFormat.Culture, $"Harvest up to ₹{unusedExempt:N0} unused LTCG exemption before 31 Mar"),
                    taxSaved,
                    0m,
                    "None (re-buy after settlement if staying invested)",
                    "Only applies to listed equity / equity-oriented mutual funds held > 12 months. Check exit loads & STT/brokerage.",
                    "Resets cost basis higher tax-free before the annual ₹1,25,000 Sec. 198 exemption expires on 31 March."));
            }

            // M5.5 Tax-loss harvesting on open lots showing unrealized loss
            var unrealizedLosses = lots
                .Where(l => !l.SellDate.HasValue && l.SaleValue > 0m && l.SaleValue < l.BuyCost)
                .ToList();
            if (unrealizedLosses.Count > 0)
            {
                var lossTotal = unrealizedLosses.Sum(l => l.BuyCost - l.SaleValue);
                var potentialTaxSaved = RoundingHelper.RoundRupee(lossTotal * cg.LtcgEquityRate * (1m + rule.CessRate));
                ideas.Add(new OptimisationIdea(
                    "loss-harvest",
                    string.Create(IndianFormat.Culture, $"Review ₹{lossTotal:N0} unrealized losses for harvesting"),
                    potentialTaxSaved,
                    0m,
                    "1–2 trading days out of market",
                    "Verify fund exit load, brokerage, STT, and market move risk during settlement window before selling.",
                    $"Booking losses can offset capital gains or carry forward up to {cg.LossCarryForwardYears} tax years."));
            }
        }

        return ideas;
    }

    /// <summary>M5.3: Compares a salaried CTC offer vs a consulting contract after tax, PF, gratuity, and self-funded health insurance.</summary>
    public static SalaryVsConsultingComparison CompareSalaryVsConsulting(
        string taxYear,
        decimal salariedCtc,
        decimal consultingContract,
        decimal annualHealthInsuranceCost,
        TaxRuleProfile rule,
        decimal pfRate = 0.12m,
        decimal gratuityRate = 0.0481m)
    {
        var ty = TaxYear.Parse(taxYear);
        var basic = RoundingHelper.RoundRupee(salariedCtc * 0.40m);
        var employerPf = RoundingHelper.RoundRupee(basic * pfRate);
        var gratuity = RoundingHelper.RoundRupee(basic * gratuityRate);
        var hra = RoundingHelper.RoundRupee(salariedCtc * 0.25m);
        var basket = Math.Max(0m, salariedCtc - basic - hra - employerPf - gratuity);

        var salaryPeriod = SalaryPeriod.FromSimple("Offer", ty.StartDate, ty.EndDate, basic, basket, hra, employerPf, gratuity, employeePf: employerPf, pfRate: pfRate, gratuityRate: gratuityRate);
        var salaryCmp = TaxEngine.Compare(new TaxCalculationInput(taxYear, false, [salaryPeriod], [], [], 0m, 0m, 0m, rule));
        var salaryBest = salaryCmp.RecommendedRegime == TaxRegime.New ? salaryCmp.NewRegime : salaryCmp.OldRegime;
        var salaryEconomicValue = salaryBest.AnnualTakeHome + employerPf + employerPf + gratuity; // in-hand + emp PF + employer PF + gratuity

        var receipt = new ConsultingReceipt("Contract", ty.StartDate, ty.EndDate, consultingContract, 0m, 0m, ReceiptMode.BankTransfer);
        var consultCmp = TaxEngine.Compare(new TaxCalculationInput(taxYear, false, [], [], [], 0m, 0m, 0m, rule, ConsultingReceipts: [receipt]));
        var consultBest = consultCmp.RecommendedRegime == TaxRegime.New ? consultCmp.NewRegime : consultCmp.OldRegime;
        var consultNet = consultingContract - consultBest.TotalTaxRounded - Math.Max(0m, annualHealthInsuranceCost);

        return new SalaryVsConsultingComparison(
            SalariedAnnualCtc: salariedCtc,
            SalariedNetTakeHome: salaryEconomicValue,
            SalariedTax: salaryBest.TotalTaxRounded,
            SalariedEmployerPf: employerPf,
            SalariedGratuity: gratuity,
            ConsultingAnnualContract: consultingContract,
            ConsultingTaxableProfit: consultCmp.ConsultingSummary?.TaxableProfitUsed ?? 0m,
            ConsultingTax: consultBest.TotalTaxRounded,
            ConsultingInsuranceCost: annualHealthInsuranceCost,
            ConsultingNetAfterBenefits: consultNet,
            AdvantageConsulting: consultNet - salaryEconomicValue);
    }
}
