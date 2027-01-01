using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Planner;

public sealed record GetPlannerQuery(string TaxYear) : IQuery<PlannerSummary>;

/// <summary>Deduction headroom, suggestions, cross-income optimisations, monthly cash-flow and advance-tax schedule.</summary>
public sealed class GetPlannerHandler(
    WorkspaceEvaluator evaluator,
    IRecommendationStatusRepository recommendationStatuses,
    IAttachmentRepository attachments,
    TimeProvider clock) : IQueryHandler<GetPlannerQuery, PlannerSummary>
{
    public async Task<PlannerSummary> HandleAsync(GetPlannerQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (ws, input, res) = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var statusMap = await recommendationStatuses.LoadAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var storedAttachments = await attachments.ListAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var taxYear = TaxYear.Parse(query.TaxYear);

        var suggestions = SuggestionEngine.Generate(input, res)
            .Select(s => (s, statusMap.TryGetValue(s.RuleKey, out var st) ? st : RecommendationStatus.Active))
            .ToList();

        var winner = res.RecommendedRegime == TaxRegime.New ? res.NewRegime : res.OldRegime;
        var advPayments = ws.TaxPayments
            .Where(p => p.Type is TaxPaymentType.AdvanceTax or TaxPaymentType.SelfAssessment)
            .Select(p => (p.Date, p.Amount))
            .ToList();
        var expectedSalaryTds = ws.TaxPayments
            .Where(p => p.Type == TaxPaymentType.ProjectedTds)
            .Sum(p => p.Amount);
        var isPresumptiveOnly = res.ActiveSources.HasConsulting
            && !res.ActiveSources.HasSalary
            && !res.ActiveSources.HasCapitalGains
            && !res.ActiveSources.HasOtherIncome
            && res.ConsultingSummary?.SelectedMethod == ConsultingMethod.PresumptiveSec58;
        var hasMixedPresumptive = res.ActiveSources.HasConsulting
            && res.ConsultingSummary?.SelectedMethod == ConsultingMethod.PresumptiveSec58
            && (res.ActiveSources.HasSalary || res.ActiveSources.HasCapitalGains || res.ActiveSources.HasOtherIncome);

        var advanceTax = AdvanceTaxCalculator.Calculate(
            query.TaxYear,
            winner.TotalTaxRounded,
            recordedTdsCredited: winner.TdsPaid,
            expectedSalaryTds,
            advPayments,
            isPresumptiveOnly,
            hasMixedPresumptive,
            today,
            input.RuleProfile);

        var milestones = advanceTax.Schedule
            .Select(s => new AdvanceTaxMilestone(s.Label, s.DueDate, s.CumulativePercent, s.CumulativeTarget, s.PaidByDueDate, s.Shortfall))
            .ToList();

        var optimisations = OptimisationEngine.Generate(input, res);

        return new PlannerSummary(
            res,
            ws.Deductions,
            BuildHeadrooms(ws, res, input.RuleProfile.DeductionLimits),
            storedAttachments,
            suggestions,
            ws.TaxPayments,
            ws.SalaryPeriods,
            BuildCashflow(taxYear, ws, input, res, winner, today),
            milestones,
            input.RuleProfile,
            advanceTax,
            optimisations);
    }

    private static List<DeductionHeadroomRow> BuildHeadrooms(WorkspaceSnapshot ws, TaxComparisonResult res, DeductionLimitsConfig limits)
    {
        decimal Used(DeductionCategory category) => ws.Deductions.Where(d => d.Category == category).Sum(d => d.EligibleAmount);
        bool AnySenior(DeductionCategory category) => ws.Deductions.Any(d => d.Category == category && d.IsSenior);

        var sec123Used = Used(DeductionCategory.Sec123) + (ws.Settings.AutoIncludeEmployeePfInSec123 ? res.SalarySummary.EmployeePf : 0m);
        var selfCap = AnySenior(DeductionCategory.Sec126SelfFamily) ? limits.Sec126SelfFamilySeniorMax : limits.Sec126SelfFamilyNormalMax;
        var parentCap = AnySenior(DeductionCategory.Sec126Parents) ? limits.Sec126ParentsSeniorMax : limits.Sec126ParentsNormalMax;

        DeductionHeadroomRow Row(string label, DeductionCategory category, decimal used, decimal? cap) =>
            new(label, category, used, cap, cap.HasValue ? Math.Max(0m, cap.Value - used) : 0m, "Old Regime only");

        return
        [
            Row("Sec. 123 (formerly 80C)", DeductionCategory.Sec123, sec123Used, limits.Sec123Max),
            Row("Sec. 124(3) Own NPS (80CCD(1B))", DeductionCategory.Sec124OwnNps, Used(DeductionCategory.Sec124OwnNps), limits.Sec124OwnNpsOldMax),
            Row("Sec. 126 Self/Family (80D)", DeductionCategory.Sec126SelfFamily, Used(DeductionCategory.Sec126SelfFamily), selfCap),
            Row("Sec. 126 Parents (80D)", DeductionCategory.Sec126Parents, Used(DeductionCategory.Sec126Parents), parentCap),
            Row("Home-Loan Interest (Self-occupied)", DeductionCategory.HomeLoanInterest, Used(DeductionCategory.HomeLoanInterest), limits.HomeLoanSelfOccupiedOldMax),
            Row("Sec. 133 Donations (80G)", DeductionCategory.Sec133, Used(DeductionCategory.Sec133), null),
        ];
    }

    private static List<MonthlyCashflowRow> BuildCashflow(
        TaxYear taxYear, WorkspaceSnapshot ws, TaxCalculationInput input, TaxComparisonResult res, RegimeTaxResult winner, DateOnly today)
    {
        var monthlyTax = RoundingHelper.RoundRupee(winner.TotalTaxRounded / 12m);
        var months = taxYear.Months;
        var rows = new List<MonthlyCashflowRow>(months.Length);
        for (var i = 0; i < months.Length; i++)
        {
            var (y, m) = months[i];
            var period = SalaryCalculator.FindActivePeriod(input.SalaryPeriods, y, m);
            decimal Monthly(SalaryComponentCode code) => period is null ? 0m : SalaryCalculator.SumComponent(period, code);

            var gross = period is null ? 0m : RoundingHelper.RoundRupee(
                (Monthly(SalaryComponentCode.Basic) + Monthly(SalaryComponentCode.Basket) + Monthly(SalaryComponentCode.Hra) + Monthly(SalaryComponentCode.OtherCash)) / 12m);
            var employeePf = period is null ? 0m : RoundingHelper.RoundRupee(Monthly(SalaryComponentCode.EmployeePf) / 12m);
            var professionalTax = period is null ? 0m : RoundingHelper.RoundRupee(period.ProfessionalTaxAnnual / 12m);
            var hra = i < res.HraMonthlyBreakdowns.Count ? res.HraMonthlyBreakdowns[i] : null;
            var monthEnd = new DateOnly(y, m, 1).AddMonths(1).AddDays(-1);

            rows.Add(new MonthlyCashflowRow(
                Year: y,
                Month: m,
                GrossPay: gross,
                EmployeePf: employeePf,
                ProfessionalTax: professionalTax,
                EstimatedTds: monthlyTax,
                EstimatedNetPay: gross - employeePf - professionalTax - monthlyTax,
                RentPaid: hra?.RentPaid ?? 0m,
                HraExemption: hra?.Exemption ?? 0m,
                RecordedPayments: ws.TaxPayments
                    .Where(p => p.Type != TaxPaymentType.ProjectedTds && p.Date.Year == y && p.Date.Month == m)
                    .Sum(p => p.Amount),
                IsPastMonth: monthEnd < today));
        }
        return rows;
    }
}
