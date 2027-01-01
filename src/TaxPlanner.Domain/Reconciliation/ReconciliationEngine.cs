using TaxPlanner.Domain;
using TaxPlanner.Domain.Reconciliation;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Reconciliation;

public sealed record StatementTotals(
    decimal SalaryGross,
    decimal ConsultingReceipts,
    decimal Dividends,
    decimal Interest,
    decimal CapitalGainsSaleValue,
    decimal TdsTotal);

public sealed record ReconciliationLine(
    string Field,
    decimal AppValue,
    decimal StatementValue,
    decimal Difference,
    bool HasMismatch);

public sealed record ReconciliationReport(
    List<ReconciliationLine> Lines,
    bool HasAnyMismatch);

/// <summary>M6.1: Compares Form 16 / 26AS / AIS reported totals against workspace records and lists every variance.</summary>
public static class ReconciliationEngine
{
    public static ReconciliationReport Compare(StatementTotals appTotals, StatementTotals statementTotals, decimal tolerance = 1m)
    {
        ArgumentNullException.ThrowIfNull(appTotals);
        ArgumentNullException.ThrowIfNull(statementTotals);

        ReconciliationLine Line(string field, decimal app, decimal stmt)
        {
            var diff = app - stmt;
            return new ReconciliationLine(field, app, stmt, diff, Math.Abs(diff) > tolerance);
        }

        var lines = new List<ReconciliationLine>
        {
            Line("Gross Salary", appTotals.SalaryGross, statementTotals.SalaryGross),
            Line("Consulting Receipts (excl. GST)", appTotals.ConsultingReceipts, statementTotals.ConsultingReceipts),
            Line("Dividends", appTotals.Dividends, statementTotals.Dividends),
            Line("Interest (Savings + FD)", appTotals.Interest, statementTotals.Interest),
            Line("Capital Gains Sale Value", appTotals.CapitalGainsSaleValue, statementTotals.CapitalGainsSaleValue),
            Line("Total TDS Credited", appTotals.TdsTotal, statementTotals.TdsTotal),
        };

        return new ReconciliationReport(lines, lines.Any(l => l.HasMismatch));
    }
}
