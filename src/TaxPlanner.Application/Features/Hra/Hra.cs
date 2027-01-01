using System.Globalization;
using System.Text;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Hra;

public sealed record GetHraAnalysisQuery(string TaxYear) : IQuery<HraAnalysisResult>;

public sealed class GetHraAnalysisHandler(WorkspaceEvaluator evaluator) : IQueryHandler<GetHraAnalysisQuery, HraAnalysisResult>
{
    public Task<HraAnalysisResult> HandleAsync(GetHraAnalysisQuery query, CancellationToken cancellationToken = default) =>
        HraAnalysis.BuildAsync(evaluator, query?.TaxYear ?? throw new ArgumentNullException(nameof(query)), cancellationToken);
}

public sealed record ExportHraCsvQuery(string TaxYear) : IQuery<string>;

public sealed class ExportHraCsvHandler(WorkspaceEvaluator evaluator) : IQueryHandler<ExportHraCsvQuery, string>
{
    public async Task<string> HandleAsync(ExportHraCsvQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var analysis = await HraAnalysis.BuildAsync(evaluator, query.TaxYear, cancellationToken).ConfigureAwait(false);
        var sb = new StringBuilder();
        sb.AppendLine("Month,City,IsMetro,EligibleSalary,HraReceived,RentPaid,LimbActualHra,LimbCityPercent,LimbRentMinus10,Exemption,LimitingLimb");
        foreach (var m in analysis.Months)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{m.Year}-{m.Month:D2},\"{m.City.Replace("\"", "\"\"", StringComparison.Ordinal)}\",{m.IsMetro},{m.EligibleSalary},{m.HraReceived},{m.RentPaid},{m.LimbActualHra},{m.LimbCityPercent},{m.LimbRentMinus10},{m.Exemption},\"{m.LimitingLimb}\"");
        }
        return sb.ToString();
    }
}

public sealed record AddRentPeriodCommand(
    string TaxYear,
    DateOnly StartDate,
    DateOnly EndDate,
    string City,
    decimal MonthlyRent,
    LandlordRelationship LandlordRelationship,
    bool LandlordPanAvailable,
    ProofStatus DocumentationStatus,
    long Id = 0) : ICommand;

public sealed class AddRentPeriodHandler(IRentPeriodRepository rentPeriods) : ICommandHandler<AddRentPeriodCommand, Result>
{
    public async Task<Result> HandleAsync(AddRentPeriodCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.EndDate < command.StartDate)
            return Error.Validation("rent.dates", "End date must be on or after start date.");

        await rentPeriods.SaveAsync(new PersistedRentPeriod(
            Id: command.Id,
            TaxYear: command.TaxYear,
            StartDate: command.StartDate,
            EndDate: command.EndDate,
            City: string.IsNullOrWhiteSpace(command.City) ? PlanningDefaults.City : command.City.Trim(),
            MonthlyRent: Math.Max(0m, command.MonthlyRent),
            LandlordRelationship: command.LandlordRelationship,
            LandlordPanAvailable: command.LandlordPanAvailable,
            DocumentationStatus: command.DocumentationStatus), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record DeleteRentPeriodCommand(long Id) : ICommand;

public sealed class DeleteRentPeriodHandler(IRentPeriodRepository rentPeriods) : ICommandHandler<DeleteRentPeriodCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteRentPeriodCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await rentPeriods.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

internal static class HraAnalysis
{
    public static async Task<HraAnalysisResult> BuildAsync(WorkspaceEvaluator evaluator, string taxYear, CancellationToken cancellationToken)
    {
        var (ws, input, res) = await evaluator.EvaluateAsync(taxYear, cancellationToken).ConfigureAwait(false);
        var city = ws.RentPeriods.FirstOrDefault()?.City ?? PlanningDefaults.City;
        decimal maxExemption = 0m;
        decimal thresholdMonthly = 0m;
        decimal? breakEven = null;
        List<RentScenarioPoint> scenarios = [];

        if (res.SalarySummary.Basic > 0m)
        {
            (maxExemption, thresholdMonthly) = HraCalculator.CalculateThresholdRent(taxYear, input.SalaryPeriods, city, input.RuleProfile);
            breakEven = TaxEngine.SolveBreakEvenMonthlyRent(input, city)?.BreakEvenMonthlyRent;
            var currentRent = ws.RentPeriods.FirstOrDefault()?.MonthlyRent ?? 0m;
            scenarios = HraCalculator.BuildRentScenarios(input, city, currentRent, breakEven);
        }

        return new HraAnalysisResult(
            ws.RentPeriods, res.HraMonthlyBreakdowns, scenarios, res.OldRegime.HraExemption,
            maxExemption, thresholdMonthly, breakEven, city, input.RuleProfile);
    }
}