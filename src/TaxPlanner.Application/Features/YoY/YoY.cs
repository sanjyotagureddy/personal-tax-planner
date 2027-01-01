using System.Globalization;
using System.Text;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;

namespace TaxPlanner.Application.Features.YoY;

public sealed record SimulateYoYQuery(
    string TaxYear,
    int Years,
    decimal AnnualHikePercent,
    HikeBasis Basis = HikeBasis.BaseSalary,
    decimal AnnualRentIncreasePercent = 0m,
    decimal EmployerNpsRatePercent = 0m) : IQuery<List<YoYProjectionRow>>;

public sealed class SimulateYoYHandler(WorkspaceEvaluator evaluator) : IQueryHandler<SimulateYoYQuery, List<YoYProjectionRow>>
{
    public Task<List<YoYProjectionRow>> HandleAsync(SimulateYoYQuery query, CancellationToken cancellationToken = default) =>
        YoYProjection.RunAsync(evaluator, query, cancellationToken);
}

public sealed record ExportYoYCsvQuery(SimulateYoYQuery Simulation) : IQuery<string>;

public sealed class ExportYoYCsvHandler(WorkspaceEvaluator evaluator) : IQueryHandler<ExportYoYCsvQuery, string>
{
    public async Task<string> HandleAsync(ExportYoYCsvQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await YoYProjection.RunAsync(evaluator, query.Simulation, cancellationToken).ConfigureAwait(false);
        var sb = new StringBuilder();
        sb.AppendLine("Tax Year,Annual CTC,Base Gross,Monthly Rent,HRA Exemption,Old Tax,New Tax,Winner,Best Tax,Effective Rate %,Annual Take-Home,Monthly Take-Home,YoY Net Δ %,Cumulative Take-Home,Milestones");
        foreach (var r in rows)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{r.TaxYearLabel},{r.AnnualCtc},{r.BaseSalaryGross},{r.MonthlyRent},{r.HraExemption},{r.OldTax},{r.NewTax},{r.RecommendedRegime},{r.BestTax},{r.EffectiveTaxRate * 100m:F2},{r.AnnualTakeHome},{r.MonthlyTakeHome},{r.YearlyTakeHomeGrowthPercent:F2},{r.CumulativeTakeHome},\"{string.Join("; ", r.Milestones)}\"");
        }
        return sb.ToString();
    }
}

internal static class YoYProjection
{
    public static async Task<List<YoYProjectionRow>> RunAsync(WorkspaceEvaluator evaluator, SimulateYoYQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        return YoYSimulator.Simulate(evaluated.Input, new YoYSimulationRequest(
            BaseTaxYear: query.TaxYear,
            Years: query.Years,
            AnnualHikePercent: query.AnnualHikePercent,
            Basis: query.Basis,
            AnnualRentIncreasePercent: query.AnnualRentIncreasePercent,
            EmployerNpsRatePercent: Math.Clamp(query.EmployerNpsRatePercent, 0m, 14m)));
    }
}