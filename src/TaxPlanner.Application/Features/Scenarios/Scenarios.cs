using System.Globalization;
using System.Text;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;

namespace TaxPlanner.Application.Features.Scenarios;

public sealed record ScenariosView(
    TaxComparisonResult BaselineTax,
    HikeScenarioResult? Preview,
    List<(PersistedScenario Saved, HikeScenarioResult Result)> Saved);

/// <summary>Baseline tax, a live preview of the draft scenario, and all saved scenarios evaluated once against the same workspace.</summary>
public sealed record GetScenariosQuery(string TaxYear, PersistedScenario? Draft = null) : IQuery<ScenariosView>;

public sealed class GetScenariosHandler(WorkspaceEvaluator evaluator, IScenarioRepository scenarios) : IQueryHandler<GetScenariosQuery, ScenariosView>
{
    public async Task<ScenariosView> HandleAsync(GetScenariosQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var saved = await ScenarioEvaluation.EvaluateSavedAsync(scenarios, evaluated.Input, query.TaxYear, cancellationToken).ConfigureAwait(false);
        var preview = query.Draft is null ? null : ScenarioSolver.Solve(evaluated.Input, query.Draft);
        return new ScenariosView(evaluated.Result, preview, saved);
    }
}

public sealed record PreviewScenarioQuery(PersistedScenario Draft) : IQuery<HikeScenarioResult?>;

public sealed class PreviewScenarioHandler(WorkspaceEvaluator evaluator) : IQueryHandler<PreviewScenarioQuery, HikeScenarioResult?>
{
    public async Task<HikeScenarioResult?> HandleAsync(PreviewScenarioQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.Draft.TaxYear, cancellationToken).ConfigureAwait(false);
        return ScenarioSolver.Solve(evaluated.Input, query.Draft);
    }
}

public sealed record SaveScenarioCommand(PersistedScenario Scenario) : ICommand<Result<long>>;

public sealed class SaveScenarioHandler(IScenarioRepository scenarios, TimeProvider clock) : ICommandHandler<SaveScenarioCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(SaveScenarioCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var scenario = string.IsNullOrEmpty(command.Scenario.CreatedAtUtc)
            ? command.Scenario with { CreatedAtUtc = clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture) }
            : command.Scenario;
        return await scenarios.SaveAsync(scenario, cancellationToken).ConfigureAwait(false);
    }
}

public sealed record DuplicateScenarioCommand(long Id) : ICommand<Result<long>>;

public sealed class DuplicateScenarioHandler(IScenarioRepository scenarios, TimeProvider clock) : ICommandHandler<DuplicateScenarioCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(DuplicateScenarioCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var source = await scenarios.FindAsync(command.Id, cancellationToken).ConfigureAwait(false);
        if (source is null)
            return Error.NotFound("scenario.not_found", "Scenario no longer exists.");

        return await scenarios.SaveAsync(source with
        {
            Id = 0,
            Name = $"{source.Name} (Copy)",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        }, cancellationToken).ConfigureAwait(false);
    }
}

public sealed record RenameScenarioCommand(long Id, string? NewName) : ICommand;

public sealed class RenameScenarioHandler(IScenarioRepository scenarios) : ICommandHandler<RenameScenarioCommand, Result>
{
    public async Task<Result> HandleAsync(RenameScenarioCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.NewName))
            return Error.Validation("scenario.name", "Scenario name is required.");

        await scenarios.RenameAsync(command.Id, command.NewName.Trim(), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record DeleteScenarioCommand(long Id) : ICommand;

public sealed class DeleteScenarioHandler(IScenarioRepository scenarios) : ICommandHandler<DeleteScenarioCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteScenarioCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await scenarios.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record ExportScenariosCsvQuery(string TaxYear) : IQuery<string>;

public sealed class ExportScenariosCsvHandler(WorkspaceEvaluator evaluator, IScenarioRepository scenarios) : IQueryHandler<ExportScenariosCsvQuery, string>
{
    public async Task<string> HandleAsync(ExportScenariosCsvQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var saved = await ScenarioEvaluation.EvaluateSavedAsync(scenarios, evaluated.Input, query.TaxYear, cancellationToken).ConfigureAwait(false);

        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var sb = new StringBuilder();
        sb.AppendLine("Scenario,Basis,Mode,Revised Basic,Revised Basket,Revised HRA,Revised PF,Revised Gratuity,Revised NPS,Revised Base,Base Change %,Revised CTC,CTC Change %,New Tax (Sec 516),Old Tax (Sec 516),Recommended Regime,Annual Post-Tax Increment,Monthly Post-Tax Increment,Effective Post-Tax Hike %");
        foreach (var (_, r) in saved)
        {
            var s = r.RevisedSummary;
            var t = r.TaxResult;
            sb.AppendLine(string.Join(',', new object[]
            {
                Quote(r.Name), "Scenario", s.EmployerNps > 0 ? "Custom/NPS" : "Solved",
                s.Basic, s.Basket, s.Hra, s.EmployerPf, s.Gratuity, s.EmployerNps,
                s.BaseSalaryGross, r.BaseChangePercent, s.AnnualCtc, r.CtcChangePercent,
                t.NewRegime.TotalTaxRounded, t.OldRegime.TotalTaxRounded, t.RecommendedRegime,
                r.AnnualPostTaxIncrement, r.MonthlyPostTaxIncrement, r.EffectivePostTaxHikePercent,
            }.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))));
        }
        return sb.ToString();
    }
}

internal static class ScenarioEvaluation
{
    public static async Task<List<(PersistedScenario Saved, HikeScenarioResult Result)>> EvaluateSavedAsync(
        IScenarioRepository scenarios, TaxCalculationInput input, string taxYear, CancellationToken cancellationToken)
    {
        var results = new List<(PersistedScenario, HikeScenarioResult)>();
        foreach (var scenario in await scenarios.ListAsync(taxYear, cancellationToken).ConfigureAwait(false))
        {
            if (ScenarioSolver.Solve(input, scenario) is { } solved)
                results.Add((scenario, solved));
        }
        return results;
    }
}