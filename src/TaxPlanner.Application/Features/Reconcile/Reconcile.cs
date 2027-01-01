using System.Globalization;
using System.Text;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Reconciliation;

namespace TaxPlanner.Application.Features.Reconcile;

public sealed record AppTotalsView(string TaxYear, StatementTotals AppTotals);

public sealed record GetAppTotalsQuery(string TaxYear) : IQuery<AppTotalsView>;

public sealed class GetAppTotalsHandler(WorkspaceEvaluator evaluator) : IQueryHandler<GetAppTotalsQuery, AppTotalsView>
{
    public async Task<AppTotalsView> HandleAsync(GetAppTotalsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (ws, _, res) = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var winner = res.RecommendedRegime == TaxRegime.New ? res.NewRegime : res.OldRegime;
        var other = ws.OtherIncomeEntries ?? [];
        var appTotals = new StatementTotals(
            SalaryGross: res.SalarySummary.BaseSalaryGross + res.NewRegime.BonusIncome,
            ConsultingReceipts: res.ConsultingSummary?.GrossReceipts ?? 0m,
            Dividends: other.Where(e => e.Type == OtherIncomeType.Dividend).Sum(e => e.Amount),
            Interest: other.Where(e => e.Type is OtherIncomeType.SavingsInterest or OtherIncomeType.FdInterest).Sum(e => e.Amount),
            CapitalGainsSaleValue: (ws.CapitalGainLots ?? []).Where(l => l.SellDate.HasValue).Sum(l => l.SaleValue),
            TdsTotal: winner.TdsPaid);
        return new AppTotalsView(query.TaxYear, appTotals);
    }
}

public sealed record ExportCaPackQuery(string TaxYear) : IQuery<string>;

/// <summary>M6.2: Generates a year-end CA pack CSV containing income, capital gains, TDS, payments, deductions, and proof status.</summary>
public sealed class ExportCaPackHandler(WorkspaceEvaluator evaluator, IAttachmentRepository attachments)
    : IQueryHandler<ExportCaPackQuery, string>
{
    public async Task<string> HandleAsync(ExportCaPackQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (ws, input, res) = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var proofList = await attachments.ListAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var winner = res.RecommendedRegime == TaxRegime.New ? res.NewRegime : res.OldRegime;
        static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Year-End CA Pack,TY {query.TaxYear},Rule {res.RuleVersion},Sources {Q(res.ActiveSources.BadgeLabel)}");
        sb.AppendLine();
        sb.AppendLine("Summary,Amount");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Recommended Regime,{res.RecommendedRegime}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Gross Salary + Bonus,{winner.GrossSalary}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Consulting Profit Used,{winner.ConsultingTaxableIncome}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Special-Rate STCG Equity,{winner.SpecialRateStcgEquity}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Special-Rate LTCG Equity,{winner.SpecialRateLtcgEquity}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Total Tax (Sec. 516),{winner.TotalTaxRounded}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Total TDS Credited,{winner.TdsPaid}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Tax Balance / Gap,{winner.TdsGap}"));
        sb.AppendLine();
        sb.AppendLine("Deduction Category,Claimed,Eligible,Proof Status,Note");
        foreach (var d in ws.Deductions)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{d.Category},{d.AmountPaid},{d.EligibleAmount},{d.ProofStatus},{Q(d.Note)}"));
        sb.AppendLine();
        sb.AppendLine("Capital Gain Security,Category,Buy Date,Sell Date,Buy Cost,Sale Value,Transfer Expenses");
        foreach (var l in ws.CapitalGainLots ?? [])
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{Q(l.SecurityName)},{l.AssetCategory},{l.BuyDate:yyyy-MM-dd},{l.SellDate:yyyy-MM-dd},{l.BuyCost},{l.SaleValue},{l.TransferExpenses}"));
        sb.AppendLine();
        sb.AppendLine("Payment Type,Date,Amount,Notes");
        foreach (var p in ws.TaxPayments)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{p.Type},{p.Date:yyyy-MM-dd},{p.Amount},{Q(p.Notes)}"));
        sb.AppendLine();
        sb.AppendLine("Proof Attachment,Category,Size Bytes,SHA-256");
        foreach (var a in proofList)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{Q(a.OriginalFileName)},{a.OwnerType},{a.SizeBytes},{a.Sha256}"));
        return sb.ToString();
    }
}
