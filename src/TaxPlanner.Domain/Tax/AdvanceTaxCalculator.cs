using TaxPlanner.Domain;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tax;

public sealed record AdvanceTaxInstallment(
    string Label,
    DateOnly DueDate,
    decimal CumulativePercent,
    decimal CumulativeTarget,
    decimal PaidByDueDate,
    decimal Shortfall,
    decimal EstimatedSec425Interest);

public sealed record AdvanceTaxSummary(
    decimal TotalTax,
    decimal TotalTdsCredited,
    decimal ExpectedSalaryTds,
    decimal NetAdvanceTaxLiability,
    decimal AdvanceTaxPaid,
    decimal BalanceRemaining,
    bool IsAdvanceTaxRequired,
    bool UsesPresumptiveSingleInstallment,
    DateOnly? NextDueDate,
    decimal NextDueAmount,
    decimal EstimatedSec423Interest,
    decimal EstimatedSec424Interest,
    decimal EstimatedSec425Interest,
    decimal TotalEstimatedInterest,
    List<AdvanceTaxInstallment> Schedule,
    List<ValidationWarning> Warnings);

/// <summary>Advance-tax liability, installment schedule, and Sec. 423–425 (234A/B/C) interest estimator.</summary>
public static class AdvanceTaxCalculator
{
    public static AdvanceTaxSummary Calculate(
        string taxYear,
        decimal totalTax,
        decimal recordedTdsCredited,
        decimal expectedSalaryTds,
        IReadOnlyList<(DateOnly Date, decimal Amount)> advanceTaxPayments,
        bool isPresumptiveOnly,
        bool hasMixedIncomeWithPresumptive,
        DateOnly today,
        TaxRuleProfile rule,
        int lateFilingMonths = 0,
        int sec424Months = 0)
    {
        ArgumentNullException.ThrowIfNull(advanceTaxPayments);
        ArgumentNullException.ThrowIfNull(rule);

        var cfg = rule.AdvanceTax ?? DefaultRules();
        var ty = TaxYear.Parse(taxYear);
        var warnings = new List<ValidationWarning>();

        var totalTds = recordedTdsCredited + Math.Max(0m, expectedSalaryTds);
        var netLiability = Math.Max(0m, totalTax - totalTds);
        var totalPaid = advanceTaxPayments.Sum(p => Math.Max(0m, p.Amount));
        var balance = Math.Max(0m, netLiability - totalPaid);
        var required = netLiability >= cfg.LiabilityThreshold;

        if (hasMixedIncomeWithPresumptive)
        {
            warnings.Add(new ValidationWarning(
                "AdvanceTaxPresumptiveMixedConfirm",
                WarningSeverity.Info,
                "Both Sec. 58 presumptive income and other income exist: confirm with your CA whether the single 15 March installment applies only to presumptive tax while other income follows quarterly installments."));
        }

        var schedule = new List<AdvanceTaxInstallment>();
        decimal sec425Total = 0m;

        if (isPresumptiveOnly)
        {
            var due = new DateOnly(ty.StartYear + 1, cfg.PresumptiveSingleDueMonth, cfg.PresumptiveSingleDueDay);
            var target = required ? RoundingHelper.RoundRupee(netLiability) : 0m;
            var paid = advanceTaxPayments.Where(p => p.Date <= due).Sum(p => Math.Max(0m, p.Amount));
            var shortfall = Math.Max(0m, target - paid);
            var interest = required && shortfall > 0m && due < today
                ? RoundingHelper.RoundRupee(shortfall * cfg.DefaultInterestRatePerMonth)
                : 0m;
            sec425Total += interest;
            schedule.Add(new AdvanceTaxInstallment("Single (100% Presumptive)", due, 1.00m, target, paid, shortfall, interest));
        }
        else
        {
            for (var i = 0; i < cfg.Installments.Count; i++)
            {
                var inst = cfg.Installments[i];
                var year = inst.Month >= 4 ? ty.StartYear : ty.StartYear + 1;
                var due = new DateOnly(year, inst.Month, inst.Day);
                var target = required ? RoundingHelper.RoundRupee(netLiability * inst.CumulativePercent) : 0m;
                var paid = advanceTaxPayments.Where(p => p.Date <= due).Sum(p => Math.Max(0m, p.Amount));
                var shortfall = Math.Max(0m, target - paid);
                var months = i == cfg.Installments.Count - 1 ? 1 : 3;
                var interest = required && shortfall > 0m && due < today
                    ? RoundingHelper.RoundRupee(shortfall * cfg.DefaultInterestRatePerMonth * months)
                    : 0m;
                sec425Total += interest;
                schedule.Add(new AdvanceTaxInstallment($"{inst.Label} ({inst.CumulativePercent:P0})", due, inst.CumulativePercent, target, paid, shortfall, interest));
            }
        }

        // Sec. 424 (old 234B): shortfall if total advance tax < 90% of net liability
        var sec424 = 0m;
        if (required && totalPaid < netLiability * cfg.MinAdvanceTaxShareForNoSec424 && sec424Months > 0)
            sec424 = RoundingHelper.RoundRupee(balance * cfg.DefaultInterestRatePerMonth * sec424Months);

        // Sec. 423 (old 234A): late filing interest on unpaid balance
        var sec423 = 0m;
        if (balance > 0m && lateFilingMonths > 0)
            sec423 = RoundingHelper.RoundRupee(balance * cfg.DefaultInterestRatePerMonth * lateFilingMonths);

        var next = schedule.FirstOrDefault(s => s.DueDate >= today && s.Shortfall > 0m)
            ?? schedule.FirstOrDefault(s => s.Shortfall > 0m);

        return new AdvanceTaxSummary(
            TotalTax: totalTax,
            TotalTdsCredited: recordedTdsCredited,
            ExpectedSalaryTds: expectedSalaryTds,
            NetAdvanceTaxLiability: netLiability,
            AdvanceTaxPaid: totalPaid,
            BalanceRemaining: balance,
            IsAdvanceTaxRequired: required,
            UsesPresumptiveSingleInstallment: isPresumptiveOnly,
            NextDueDate: required ? next?.DueDate : null,
            NextDueAmount: required ? (next?.Shortfall ?? 0m) : 0m,
            EstimatedSec423Interest: sec423,
            EstimatedSec424Interest: sec424,
            EstimatedSec425Interest: sec425Total,
            TotalEstimatedInterest: sec423 + sec424 + sec425Total,
            Schedule: schedule,
            Warnings: warnings);
    }

    public static AdvanceTaxRuleConfig DefaultRules() => new(
        LiabilityThreshold: 10_000m,
        DefaultInterestRatePerMonth: 0.01m,
        MinAdvanceTaxShareForNoSec424: 0.90m,
        LateFilingCitation: "Sec. 423, Income-tax Act, 2025 (formerly Sec. 234A)",
        DefaultInterestCitation: "Sec. 424, Income-tax Act, 2025 (formerly Sec. 234B)",
        DefermentInterestCitation: "Sec. 425, Income-tax Act, 2025 (formerly Sec. 234C)",
        PresumptiveSingleDueMonth: 3,
        PresumptiveSingleDueDay: 15,
        Installments:
        [
            new("Q1", 6, 15, 0.15m),
            new("Q2", 9, 15, 0.45m),
            new("Q3", 12, 15, 0.75m),
            new("Q4", 3, 15, 1.00m),
        ],
        Sources: []);
}
