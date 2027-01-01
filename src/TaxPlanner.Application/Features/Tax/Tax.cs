using System.Globalization;
using System.Text;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Application.Features.Scenarios;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Tax;

public sealed record TaxCalculatorView(
    WorkspaceSnapshot Workspace,
    TaxComparisonResult Baseline,
    List<(PersistedScenario Saved, HikeScenarioResult Result)> Scenarios);

public sealed record GetTaxCalculatorQuery(string TaxYear) : IQuery<TaxCalculatorView>;

public sealed class GetTaxCalculatorHandler(WorkspaceEvaluator evaluator, IScenarioRepository scenarios) : IQueryHandler<GetTaxCalculatorQuery, TaxCalculatorView>
{
    public async Task<TaxCalculatorView> HandleAsync(GetTaxCalculatorQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var saved = await ScenarioEvaluation.EvaluateSavedAsync(scenarios, evaluated.Input, query.TaxYear, cancellationToken).ConfigureAwait(false);
        return new TaxCalculatorView(evaluated.Workspace, evaluated.Result, saved);
    }
}

public sealed record BonusTaxBreakdown(
    decimal BonusAmount,
    decimal NewBaseTax,
    decimal NewBonusTax,
    decimal OldBaseTax,
    decimal OldBonusTax)
{
    public decimal BaseTaxFor(TaxRegime regime) => regime == TaxRegime.New ? NewBaseTax : OldBaseTax;
    public decimal BonusTaxFor(TaxRegime regime) => regime == TaxRegime.New ? NewBonusTax : OldBonusTax;
}

public sealed record PreviewWhatIfQuery(WhatIfPreviewRequest Request) : IQuery<TaxComparisonResult>;

/// <summary>Recalculates tax for ad-hoc rent/deduction inputs, optionally on top of a saved scenario, without persisting anything.</summary>
public sealed class PreviewWhatIfHandler(WorkspaceEvaluator evaluator, IScenarioRepository scenarios) : IQueryHandler<PreviewWhatIfQuery, TaxComparisonResult>
{
    public async Task<TaxComparisonResult> HandleAsync(PreviewWhatIfQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var input = await TaxInputBuilder.BuildEffectiveInputAsync(evaluator, scenarios, query.Request, cancellationToken).ConfigureAwait(false);
        return TaxEngine.Compare(input);
    }
}

public sealed record GetBonusBreakdownQuery(WhatIfPreviewRequest Request) : IQuery<BonusTaxBreakdown?>;

/// <summary>Computes the exact incremental tax liability attributable to annual bonus (slabs, surcharge, marginal relief, cess, Sec. 516).</summary>
public sealed class GetBonusBreakdownHandler(WorkspaceEvaluator evaluator, IScenarioRepository scenarios) : IQueryHandler<GetBonusBreakdownQuery, BonusTaxBreakdown?>
{
    public async Task<BonusTaxBreakdown?> HandleAsync(GetBonusBreakdownQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var input = await TaxInputBuilder.BuildEffectiveInputAsync(evaluator, scenarios, query.Request, cancellationToken).ConfigureAwait(false);
        var withBonus = TaxEngine.Compare(input);
        if (withBonus.NewRegime.BonusIncome <= 0m)
            return null;

        var withoutBonus = TaxEngine.Compare(input with { BonusItems = null });
        return new BonusTaxBreakdown(
            BonusAmount: withBonus.NewRegime.BonusIncome,
            NewBaseTax: withoutBonus.NewRegime.TotalTaxRounded,
            NewBonusTax: withBonus.NewRegime.TotalTaxRounded - withoutBonus.NewRegime.TotalTaxRounded,
            OldBaseTax: withoutBonus.OldRegime.TotalTaxRounded,
            OldBonusTax: withBonus.OldRegime.TotalTaxRounded - withoutBonus.OldRegime.TotalTaxRounded);
    }
}

internal static class TaxInputBuilder
{
    public static async Task<TaxCalculationInput> BuildEffectiveInputAsync(
        WorkspaceEvaluator evaluator,
        IScenarioRepository scenarios,
        WhatIfPreviewRequest request,
        CancellationToken cancellationToken)
    {
        var baseInput = (await evaluator.EvaluateAsync(request.TaxYear, cancellationToken).ConfigureAwait(false)).Input;
        var taxYear = TaxYear.Parse(request.TaxYear);
        var periods = request.IncludeSalary ? baseInput.SalaryPeriods : [];
        var bonuses = request.IncludeSalary ? baseInput.BonusItems : null;
        string bonusLabel = PlanningDefaults.BonusLabel;
        DateOnly bonusDate = taxYear.EndDate;

        if (request.IncludeSalary
            && request.ScenarioId is > 0
            && await scenarios.FindAsync(request.ScenarioId.Value, cancellationToken).ConfigureAwait(false) is { } scenario
            && scenario.TaxYear == request.TaxYear
            && HikeSolver.SelectBaselinePeriod(baseInput.SalaryPeriods) is { } baseline
            && ScenarioSolver.Solve(baseInput, scenario) is { } solved)
        {
            periods = HikeSolver.ReplacePeriod(baseInput.SalaryPeriods, baseline, solved.RevisedPeriod, scenario.EffectiveDate);
            if (ScenarioSolver.BonusFor(scenario) is { } scenarioBonus)
            {
                bonuses = [scenarioBonus];
                bonusLabel = scenarioBonus.Label;
                bonusDate = scenarioBonus.PaymentDate;
            }
        }

        if (request.IncludeSalary && request.BonusAmount is { } overrideBonus)
            bonuses = overrideBonus > 0m ? [new BonusItem(bonusLabel, Math.Max(0m, overrideBonus), bonusDate)] : null;

        List<RentPeriod> rents;
        if (!request.IncludeSalary)
        {
            rents = [];
        }
        else if (request.SwitchRentFromDate is { } sw && request.SwitchMonthlyRent is > 0m)
        {
            var swCity = string.IsNullOrWhiteSpace(request.SwitchCity) ? request.City : request.SwitchCity.Trim();
            if (sw > taxYear.StartDate && sw <= taxYear.EndDate)
            {
                rents = [];
                if (request.MonthlyRent > 0m)
                    rents.Add(new RentPeriod(taxYear.StartDate, sw.AddDays(-1), request.City, request.MonthlyRent, LandlordPanAvailable: true));
                rents.Add(new RentPeriod(sw, taxYear.EndDate, swCity, request.SwitchMonthlyRent.Value, LandlordPanAvailable: true));
            }
            else
            {
                rents = [new RentPeriod(taxYear.StartDate, taxYear.EndDate, swCity, request.SwitchMonthlyRent.Value, LandlordPanAvailable: true)];
            }
        }
        else if (baseInput.RentPeriods.Count > 1 && request.MonthlyRent == baseInput.RentPeriods.OrderBy(r => r.StartDate).First().MonthlyRent)
        {
            rents = baseInput.RentPeriods;
        }
        else if (request.MonthlyRent > 0m)
        {
            rents = [new RentPeriod(taxYear.StartDate, taxYear.EndDate, request.City, request.MonthlyRent, LandlordPanAvailable: true)];
        }
        else
        {
            rents = [];
        }

        return baseInput with
        {
            SalaryPeriods = periods,
            BonusItems = bonuses,
            RentPeriods = rents,
            Deductions = [.. request.ToDeductionItems()],
            OtherTaxableIncome = request.IncludeOtherIncome ? request.OtherTaxableIncome : 0m,
            TdsPaid = request.IncludeSalary ? request.TdsPaid : 0m,
            ConsultingReceipts = request.IncludeConsulting ? baseInput.ConsultingReceipts : null,
            ConsultingExpenses = request.IncludeConsulting ? baseInput.ConsultingExpenses : null,
            CapitalGainLots = request.IncludeCapitalGains ? baseInput.CapitalGainLots : null,
            OtherIncomeEntries = request.IncludeOtherIncome ? baseInput.OtherIncomeEntries : null,
        };
    }
}

public sealed record SaveTaxAssumptionsCommand(WhatIfPreviewRequest Request) : ICommand<Result<TaxComparisonResult>>;

/// <summary>
/// Persists Tax Calculator inputs in one transaction: replaces calculator-managed deductions, upserts a single
/// full-year rent (never overwriting split rent schedules from the HRA page) and the aggregate TDS entry.
/// </summary>
public sealed class SaveTaxAssumptionsHandler(
    WorkspaceEvaluator evaluator,
    IUnitOfWork unitOfWork,
    ITaxYearSettingsRepository settings,
    IDeductionRepository deductions,
    IRentPeriodRepository rentPeriods,
    ITaxPaymentRepository taxPayments) : ICommandHandler<SaveTaxAssumptionsCommand, Result<TaxComparisonResult>>
{
    public const string TaxCalculatorTdsNote = "TaxCalculator";
    public const string TaxCalculatorDeductionNote = "Saved from Tax Calculator";

    private static readonly DeductionCategory[] ManagedCategories =
    [
        DeductionCategory.Sec123, DeductionCategory.Sec124OwnNps, DeductionCategory.Sec126SelfFamily,
        DeductionCategory.Sec126Parents, DeductionCategory.Sec133, DeductionCategory.HomeLoanInterest,
    ];

    public async Task<Result<TaxComparisonResult>> HandleAsync(SaveTaxAssumptionsCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var request = command.Request;
        var taxYear = TaxYear.Parse(request.TaxYear);
        var city = string.IsNullOrWhiteSpace(request.City) ? PlanningDefaults.City : request.City.Trim();

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var current = await evaluator.LoadSettingsAsync(request.TaxYear, ct).ConfigureAwait(false);
            await settings.SaveAsync(current with
            {
                OtherTaxableIncome = Math.Max(0m, request.OtherTaxableIncome),
                BonusAmount = request.BonusAmount.HasValue ? Math.Max(0m, request.BonusAmount.Value) : current.BonusAmount,
            }, ct).ConfigureAwait(false);

            await deductions.DeleteByCategoriesAsync(request.TaxYear, ManagedCategories, ct).ConfigureAwait(false);
            foreach (var d in request.ToDeductionItems())
            {
                await deductions.SaveAsync(new PersistedDeduction(
                    0, request.TaxYear, d.Category, d.AmountPaid, d.EligibleAmount, d.IsSenior,
                    PlanningStatus.Planned, ProofStatus.NotStarted, TaxCalculatorDeductionNote), ct).ConfigureAwait(false);
            }

            var rents = await rentPeriods.ListAsync(request.TaxYear, ct).ConfigureAwait(false);
            if (request.SwitchRentFromDate is { } sw && request.SwitchMonthlyRent is > 0m && sw > taxYear.StartDate && sw <= taxYear.EndDate)
            {
                var swCity = string.IsNullOrWhiteSpace(request.SwitchCity) ? city : request.SwitchCity.Trim();
                foreach (var oldRent in rents)
                    await rentPeriods.DeleteAsync(oldRent.Id, ct).ConfigureAwait(false);
                if (request.MonthlyRent > 0m)
                {
                    await rentPeriods.SaveAsync(new PersistedRentPeriod(
                        0, request.TaxYear, taxYear.StartDate, sw.AddDays(-1), city, Math.Max(0m, request.MonthlyRent),
                        LandlordRelationship.Unspecified, LandlordPanAvailable: true, ProofStatus.NotStarted), ct).ConfigureAwait(false);
                }
                await rentPeriods.SaveAsync(new PersistedRentPeriod(
                    0, request.TaxYear, sw, taxYear.EndDate, swCity, Math.Max(0m, request.SwitchMonthlyRent.Value),
                    LandlordRelationship.Unspecified, LandlordPanAvailable: true, ProofStatus.NotStarted), ct).ConfigureAwait(false);
            }
            else if (rents.Count <= 1)
            {
                var monthlyRent = Math.Max(0m, request.MonthlyRent);
                if (rents.Count == 1)
                {
                    await rentPeriods.SaveAsync(rents[0] with { City = city, MonthlyRent = monthlyRent }, ct).ConfigureAwait(false);
                }
                else if (monthlyRent > 0m)
                {
                    await rentPeriods.SaveAsync(new PersistedRentPeriod(
                        0, request.TaxYear, taxYear.StartDate, taxYear.EndDate, city, monthlyRent,
                        LandlordRelationship.Unspecified, LandlordPanAvailable: false, ProofStatus.NotStarted), ct).ConfigureAwait(false);
                }
            }

            await taxPayments.DeleteByTypeAndNoteAsync(request.TaxYear, TaxPaymentType.Tds, TaxCalculatorTdsNote, ct).ConfigureAwait(false);
            if (request.TdsPaid > 0m)
            {
                await taxPayments.SaveAsync(new PersistedTaxPayment(
                    0, request.TaxYear, null, TaxPaymentType.Tds, new DateOnly(taxYear.StartYear, 12, 31),
                    Math.Max(0m, request.TdsPaid), TaxCalculatorTdsNote), ct).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);

        return (await evaluator.EvaluateAsync(request.TaxYear, cancellationToken).ConfigureAwait(false)).Result;
    }
}

public sealed record SaveSnapshotsCommand(string TaxYear, TaxComparisonResult Comparison) : ICommand;

public sealed class SaveSnapshotsHandler(IUnitOfWork unitOfWork, ISnapshotRepository snapshots) : ICommandHandler<SaveSnapshotsCommand, Result>
{
    public async Task<Result> HandleAsync(SaveSnapshotsCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await snapshots.AddAsync(command.TaxYear, command.Comparison.NewRegime, command.Comparison.RuleVersion, ct).ConfigureAwait(false);
            await snapshots.AddAsync(command.TaxYear, command.Comparison.OldRegime, command.Comparison.RuleVersion, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record ExportTaxComparisonCsvQuery(string TaxYear) : IQuery<string>;

public sealed class ExportTaxComparisonCsvHandler(WorkspaceEvaluator evaluator) : IQueryHandler<ExportTaxComparisonCsvQuery, string>
{
    public async Task<string> HandleAsync(ExportTaxComparisonCsvQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var res = (await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false)).Result;
        var (n, o) = (res.NewRegime, res.OldRegime);
        var sb = new StringBuilder();
        sb.AppendLine("Line Item,New Regime,Old Regime");
        void Line(string label, decimal newValue, decimal oldValue) =>
            sb.AppendLine(CultureInfo.InvariantCulture, $"{label},{newValue},{oldValue}");

        Line("Gross Salary", n.GrossSalary, o.GrossSalary);
        if (n.BonusIncome > 0m || o.BonusIncome > 0m)
            Line("Bonus / Variable Pay", n.BonusIncome, o.BonusIncome);
        Line("HRA Exemption", n.HraExemption, o.HraExemption);
        Line("Standard Deduction", n.StandardDeduction, o.StandardDeduction);
        Line("Professional Tax", n.ProfessionalTaxDeduction, o.ProfessionalTaxDeduction);
        Line("Deductions", n.TotalDeductions, o.TotalDeductions);
        Line("Taxable Income (Sec 516)", n.TaxableIncomeRounded, o.TaxableIncomeRounded);
        Line("Slab Tax", n.SlabTax, o.SlabTax);
        Line("Rebate + Rebate MR", n.Rebate + n.RebateMarginalRelief, o.Rebate + o.RebateMarginalRelief);
        Line("Surcharge", n.Surcharge, o.Surcharge);
        Line("Surcharge Marginal Relief", n.SurchargeMarginalRelief, o.SurchargeMarginalRelief);
        Line("Cess (4%)", n.Cess, o.Cess);
        Line("Total Tax Raw", n.TotalTaxRaw, o.TotalTaxRaw);
        Line("Total Tax (Sec 516)", n.TotalTaxRounded, o.TotalTaxRounded);
        Line("Annual Take-Home", n.AnnualTakeHome, o.AnnualTakeHome);
        Line("Monthly Take-Home", n.MonthlyTakeHome, o.MonthlyTakeHome);
        return sb.ToString();
    }
}