using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Dashboard;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Web.Pages;

public sealed class YearlyIncomeModel(ITaxYearContext taxYearContext) : PageModel
{
    public WorkspaceSnapshot Workspace { get; private set; } = null!;
    public TaxComparisonResult Result { get; private set; } = null!;
    public TaxYear ActiveTaxYear { get; private set; }
    public List<EmployerFyRow> Employers { get; private set; } = [];
    public List<TimelineSegment> Timeline { get; private set; } = [];
    public List<YearlyMonthRow> Months { get; private set; } = [];
    public decimal TotalSalaryGross { get; private set; }
    public decimal BonusAmount { get; private set; }
    public decimal ConsultingGross { get; private set; }
    public decimal ConsultingTaxable { get; private set; }
    public decimal CapitalGainsRealized { get; private set; }
    public decimal CapitalGainsTaxable { get; private set; }
    public decimal OtherEntriesTotal { get; private set; }
    public decimal OneOffOtherTotal { get; private set; }
    public decimal TotalAllSourcesGross { get; private set; }

    public async Task OnGetAsync([FromServices] IQueryHandler<GetDashboardQuery, DashboardSummary> getDashboard, CancellationToken cancellationToken)
    {
        ActiveTaxYear = await taxYearContext.GetCurrentAsync(cancellationToken);
        var summary = await getDashboard.HandleAsync(new GetDashboardQuery(ActiveTaxYear.ToString()), cancellationToken);
        Workspace = summary.Workspace;
        Result = summary.Comparison;

        var tyStart = ActiveTaxYear.StartDate;
        var tyEnd = ActiveTaxYear.EndDate;
        var totalDays = tyEnd.DayNumber - tyStart.DayNumber + 1;

        var enginePairs = Workspace.SalaryPeriods
            .OrderBy(p => p.StartDate)
            .Select(p => (Persisted: p, Engine: p.ToEngineModel()))
            .ToList();
        var engineList = enginePairs.Select(x => x.Engine).ToList();

        // Build exact day-level timeline across the Tax Year
        var segments = new List<TimelineSegment>();
        var currentLabel = string.Empty;
        var currentIsGap = false;
        var currentColor = string.Empty;
        DateOnly segStart = tyStart;
        var segDays = 0;

        string ColorForIndex(int idx) => idx switch
        {
            0 => "#1e4231",
            1 => "#c25b3d",
            2 => "#3d7a5c",
            _ => "#7c9485"
        };

        var employerIndex = enginePairs.Select((x, i) => (x.Engine, Index: i)).ToDictionary(x => x.Engine, x => x.Index);
        var daysByEmployer = new Dictionary<SalaryPeriod, int>();
        var monthsWeightByEmployer = new Dictionary<SalaryPeriod, decimal>();

        for (var d = tyStart; d <= tyEnd; d = d.AddDays(1))
        {
            var active = engineList
                .Where(p => p.StartDate <= d && (p.EndDate is null || p.EndDate >= d))
                .OrderByDescending(p => p.StartDate)
                .FirstOrDefault();

            var label = active?.EmployerName ?? "Employment Gap";
            var isGap = active is null;
            var color = active is not null ? ColorForIndex(employerIndex[active]) : "#dfd7c5";

            if (active is not null)
                daysByEmployer[active] = daysByEmployer.GetValueOrDefault(active) + 1;

            if (segDays == 0)
            {
                segStart = d;
                currentLabel = label;
                currentIsGap = isGap;
                currentColor = color;
                segDays = 1;
            }
            else if (label == currentLabel && isGap == currentIsGap)
            {
                segDays++;
            }
            else
            {
                segments.Add(new TimelineSegment(currentLabel, segStart, d.AddDays(-1), segDays, (decimal)segDays / totalDays * 100m, color, currentIsGap));
                segStart = d;
                currentLabel = label;
                currentIsGap = isGap;
                currentColor = color;
                segDays = 1;
            }
        }
        if (segDays > 0)
            segments.Add(new TimelineSegment(currentLabel, segStart, tyEnd, segDays, (decimal)segDays / totalDays * 100m, currentColor, currentIsGap));
        Timeline = segments;

        // Build per-employer prorated FY rows using the exact same day-level segment logic as SalaryCalculator
        var byEmployerBasic = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerBasket = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerHra = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerOther = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerEmpPf = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerErPf = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerGratuity = new Dictionary<SalaryPeriod, decimal>();
        var byEmployerPt = new Dictionary<SalaryPeriod, decimal>();

        var receipts = Workspace.ConsultingReceipts ?? [];
        var lots = Workspace.CapitalGainLots ?? [];
        var otherEntries = Workspace.OtherIncomeEntries ?? [];
        var payments = Workspace.TaxPayments;

        var monthRows = new List<YearlyMonthRow>(12);
        foreach (var (year, month) in ActiveTaxYear.Months)
        {
            var mSegs = SalaryCalculator.GetMonthSegments(engineList, year, month);
            decimal mSalary = 0m;
            var labels = new List<string>();
            var daysInMonth = DateTime.DaysInMonth(year, month);

            foreach (var (period, weight) in mSegs)
            {
                decimal Part(decimal annual) => weight == 1m ? annual / 12m : annual * weight / 12m;
                var b = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.Basic));
                var ba = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.Basket));
                var h = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.Hra));
                var oc = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.OtherCash));
                var epf = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.EmployeePf));
                var erpf = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.EmployerPf));
                var grat = Part(SalaryCalculator.SumComponent(period, SalaryComponentCode.Gratuity));
                var pt = Part(period.ProfessionalTaxAnnual);

                byEmployerBasic[period] = byEmployerBasic.GetValueOrDefault(period) + b;
                byEmployerBasket[period] = byEmployerBasket.GetValueOrDefault(period) + ba;
                byEmployerHra[period] = byEmployerHra.GetValueOrDefault(period) + h;
                byEmployerOther[period] = byEmployerOther.GetValueOrDefault(period) + oc;
                byEmployerEmpPf[period] = byEmployerEmpPf.GetValueOrDefault(period) + epf;
                byEmployerErPf[period] = byEmployerErPf.GetValueOrDefault(period) + erpf;
                byEmployerGratuity[period] = byEmployerGratuity.GetValueOrDefault(period) + grat;
                byEmployerPt[period] = byEmployerPt.GetValueOrDefault(period) + pt;
                monthsWeightByEmployer[period] = monthsWeightByEmployer.GetValueOrDefault(period) + weight;

                mSalary += b + ba + h + oc;
                var shortName = period.EmployerName.Split('(')[0].Trim();
                labels.Add(weight == 1m ? shortName : $"{shortName} ({Math.Round(weight * daysInMonth)}d)");
            }

            var mFreelance = receipts
                .Where(r => r.InvoiceDate.Year == year && r.InvoiceDate.Month == month)
                .Sum(r => r.AmountBeforeGst);
            var mCg = lots
                .Where(l => l.SellDate.HasValue && l.SellDate.Value.Year == year && l.SellDate.Value.Month == month)
                .Sum(l => l.SaleValue - l.BuyCost - l.TransferExpenses);
            var mOther = otherEntries
                .Where(o => o.Date.Year == year && o.Date.Month == month)
                .Sum(o => o.Type == OtherIncomeType.HouseProperty
                    ? HousePropertyCalculator.Calculate(o.Amount, o.HouseProperty!).GrossRent
                    : o.Amount);
            var mTds = payments
                .Where(p => p.Type == TaxPaymentType.Tds && p.Date.Year == year && p.Date.Month == month)
                .Sum(p => p.Amount)
                + receipts.Where(r => r.InvoiceDate.Year == year && r.InvoiceDate.Month == month).Sum(r => r.TdsDeducted)
                + otherEntries.Where(o => o.Date.Year == year && o.Date.Month == month).Sum(o => o.TdsDeducted);

            monthRows.Add(new YearlyMonthRow(
                Label: new DateOnly(year, month, 1).ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                EmployerLabel: labels.Count > 0 ? string.Join(" + ", labels) : "—",
                SalaryGross: RoundingHelper.RoundRupee(mSalary),
                FreelanceGross: mFreelance,
                CapitalGainsRealized: mCg,
                OtherIncome: mOther,
                TdsRecorded: mTds));
        }
        Months = monthRows;

        Employers = [.. enginePairs.Select((pair, idx) =>
        {
            var p = pair.Persisted;
            var e = pair.Engine;
            var activeDays = daysByEmployer.GetValueOrDefault(e);
            var weightMonths = monthsWeightByEmployer.GetValueOrDefault(e);
            var basic = RoundingHelper.RoundRupee(byEmployerBasic.GetValueOrDefault(e));
            var basket = RoundingHelper.RoundRupee(byEmployerBasket.GetValueOrDefault(e));
            var hra = RoundingHelper.RoundRupee(byEmployerHra.GetValueOrDefault(e));
            var other = RoundingHelper.RoundRupee(byEmployerOther.GetValueOrDefault(e));
            var empPf = RoundingHelper.RoundRupee(byEmployerEmpPf.GetValueOrDefault(e));
            var erPf = RoundingHelper.RoundRupee(byEmployerErPf.GetValueOrDefault(e));
            var grat = RoundingHelper.RoundRupee(byEmployerGratuity.GetValueOrDefault(e));
            var pt = RoundingHelper.RoundRupee(byEmployerPt.GetValueOrDefault(e));
            var annualCtc = p.Basic + p.Basket + p.Hra + p.OtherCash + p.EmployerPf + p.Gratuity + p.EmployerNps + p.Superannuation;
            var tds = payments.Where(tp => tp.Type == TaxPaymentType.Tds && tp.EmployerPeriodId == p.Id).Sum(tp => tp.Amount);

            return new EmployerFyRow(
                Id: p.Id,
                EmployerName: p.EmployerName,
                StartDate: p.StartDate,
                EndDate: p.EndDate,
                IsPreviousEmployer: p.IsPreviousEmployer,
                ActiveDays: activeDays,
                ActiveMonths: weightMonths,
                AnnualCtc: annualCtc,
                FyBasic: basic,
                FyBasket: basket,
                FyHra: hra,
                FyOtherCash: other,
                FyGross: basic + basket + hra + other,
                FyEmployeePf: empPf,
                FyEmployerPf: erPf,
                FyGratuity: grat,
                FyProfessionalTax: pt,
                TdsCredited: tds,
                Color: ColorForIndex(idx));
        })];

        var winner = Result.RecommendedRegime == TaxRegime.New ? Result.NewRegime : Result.OldRegime;
        TotalSalaryGross = Result.SalarySummary.BaseSalaryGross;
        BonusAmount = winner.BonusIncome;
        ConsultingGross = Result.ConsultingSummary?.GrossReceipts ?? 0m;
        ConsultingTaxable = Result.ConsultingSummary?.TaxableProfitUsed ?? 0m;
        CapitalGainsRealized = lots.Where(l => l.SellDate.HasValue).Sum(l => l.SaleValue - l.BuyCost - l.TransferExpenses);
        CapitalGainsTaxable = winner.SlabRateCapitalGains + winner.SpecialRateStcgEquity + winner.SpecialRateOtherLtcg + winner.SpecialRateLtcgEquity;
        OtherEntriesTotal = otherEntries.Sum(o => o.Type == OtherIncomeType.HouseProperty
            ? HousePropertyCalculator.Calculate(o.Amount, o.HouseProperty!).GrossRent : o.Amount);
        OneOffOtherTotal = Workspace.Settings.OtherTaxableIncome;
        TotalAllSourcesGross = TotalSalaryGross + BonusAmount + ConsultingGross + Math.Max(0m, CapitalGainsRealized) + OtherEntriesTotal + OneOffOtherTotal;
    }

    public sealed record TimelineSegment(string Label, DateOnly Start, DateOnly End, int Days, decimal WidthPercent, string Color, bool IsGap);

    public sealed record EmployerFyRow(
        long Id,
        string EmployerName,
        DateOnly StartDate,
        DateOnly? EndDate,
        bool IsPreviousEmployer,
        int ActiveDays,
        decimal ActiveMonths,
        decimal AnnualCtc,
        decimal FyBasic,
        decimal FyBasket,
        decimal FyHra,
        decimal FyOtherCash,
        decimal FyGross,
        decimal FyEmployeePf,
        decimal FyEmployerPf,
        decimal FyGratuity,
        decimal FyProfessionalTax,
        decimal TdsCredited,
        string Color);

    public sealed record YearlyMonthRow(
        string Label,
        string EmployerLabel,
        decimal SalaryGross,
        decimal FreelanceGross,
        decimal CapitalGainsRealized,
        decimal OtherIncome,
        decimal TdsRecorded)
    {
        public decimal TotalGross => SalaryGross + FreelanceGross + CapitalGainsRealized + OtherIncome;
    }
}
