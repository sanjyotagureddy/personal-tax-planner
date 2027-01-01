using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Salary;

public sealed record SalaryProfileView(
    PersistedSalaryPeriod? CurrentPeriod,
    List<PersistedSalaryComponent> Components,
    SalarySummary Summary,
    TaxRuleProfile Rule,
    List<PersistedSalaryPeriod>? AllPeriods = null);

public sealed record GetSalaryProfileQuery(string TaxYear, long? PeriodId = null) : IQuery<SalaryProfileView>;

public sealed class GetSalaryProfileHandler(WorkspaceEvaluator evaluator, ISalaryComponentRepository componentRepo)
    : IQueryHandler<GetSalaryProfileQuery, SalaryProfileView>
{
    public async Task<SalaryProfileView> HandleAsync(GetSalaryProfileQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (ws, input, res) = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var ordered = ws.SalaryPeriods.OrderBy(p => p.StartDate).ToList();
        var current = query.PeriodId is > 0
            ? ordered.FirstOrDefault(p => p.Id == query.PeriodId.Value) ?? ordered.LastOrDefault()
            : ordered.LastOrDefault(p => !p.IsPreviousEmployer) ?? ordered.LastOrDefault();
        var components = current is not null
            ? await componentRepo.ListByPeriodAsync(current.Id, cancellationToken).ConfigureAwait(false)
            : [];

        if (components.Count == 0)
            components = BuildDefaultComponents(current);

        return new SalaryProfileView(current, components, res.SalarySummary, input.RuleProfile, ordered);
    }

    public static List<PersistedSalaryComponent> BuildDefaultComponents(PersistedSalaryPeriod? p)
    {
        var pid = p?.Id ?? 0;
        var list = new List<PersistedSalaryComponent>
        {
            new(0, pid, SalaryComponentCode.Basic, "Basic Salary", p?.Basic ?? 0m, 0),
            new(0, pid, SalaryComponentCode.Hra, "House Rent Allowance (HRA)", p?.Hra ?? 0m, 1),
            new(0, pid, SalaryComponentCode.Basket, "Special / Basket Allowance", p?.Basket ?? 0m, 2),
        };
        if (p is { OtherCash: > 0 })
            list.Add(new(0, pid, SalaryComponentCode.OtherCash, "Other Taxable Cash", p.OtherCash, 3));

        list.Add(new(0, pid, SalaryComponentCode.EmployerPf, "Employer PF", p?.EmployerPf ?? 0m, 4));
        list.Add(new(0, pid, SalaryComponentCode.Gratuity, "Gratuity", p?.Gratuity ?? 0m, 5));
        if (p is { EmployerNps: > 0 })
            list.Add(new(0, pid, SalaryComponentCode.EmployerNps, "Employer NPS (Sec. 124(1))", p.EmployerNps, 6));
        if (p is { Superannuation: > 0 })
            list.Add(new(0, pid, SalaryComponentCode.Superannuation, "Employer Superannuation", p.Superannuation, 7));

        list.Add(new(0, pid, SalaryComponentCode.EmployeePf, "Employee PF", p?.EmployeePf ?? 0m, 8));
        return list;
    }
}

public sealed record SalaryComponentInput(SalaryComponentCode Code, string Label, decimal AnnualAmount);

public sealed record SaveSalaryLedgerCommand(
    string TaxYear,
    long PeriodId,
    string EmployerName,
    decimal ProfessionalTaxAnnual,
    PfCalculationMode PfMode,
    decimal PfRatePercent,
    decimal GratuityRatePercent,
    decimal MinWagePercent,
    bool AutoDeriveStatutoryComponents,
    IReadOnlyList<SalaryComponentInput> Components,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    bool? IsPreviousEmployer = null) : ICommand<Result<SalarySummary>>;

/// <summary>Saves custom labeled salary line items and rolls them up into <c>salary_periods</c> atomically.</summary>
public sealed class SaveSalaryLedgerHandler(
    WorkspaceEvaluator evaluator,
    ISalaryPeriodRepository salaryPeriods,
    ISalaryComponentRepository componentRepo,
    IUnitOfWork unitOfWork)
    : ICommandHandler<SaveSalaryLedgerCommand, Result<SalarySummary>>
{
    public async Task<Result<SalarySummary>> HandleAsync(SaveSalaryLedgerCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Components.Any(c => c.AnnualAmount < 0m))
            return Error.Validation("salary.negative_component", "Salary component amounts cannot be negative.");
        if (command.Components.Any(c => string.IsNullOrWhiteSpace(c.Label)))
            return Error.Validation("salary.empty_label", "Every salary component must have a label.");

        var ws = await evaluator.LoadAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        var rule = evaluator.ResolveRule(ws);
        var taxYear = TaxYear.Parse(command.TaxYear);
        var pfRate = command.PfRatePercent / 100m;
        var gratuityRate = command.GratuityRatePercent / 100m;

        var rows = command.Components
            .Select((c, idx) => new PersistedSalaryComponent(0, 0, c.Code, c.Label.Trim(), c.AnnualAmount, idx))
            .ToList();

        decimal Sum(SalaryComponentCode code) => rows.Where(r => r.Code == code).Sum(r => r.AnnualAmount);

        var basic = Sum(SalaryComponentCode.Basic);
        var basket = Sum(SalaryComponentCode.Basket);
        var hra = Sum(SalaryComponentCode.Hra);
        var otherCash = Sum(SalaryComponentCode.OtherCash);
        var employerNps = Sum(SalaryComponentCode.EmployerNps);
        var superannuation = Sum(SalaryComponentCode.Superannuation);
        var employerPf = Sum(SalaryComponentCode.EmployerPf);
        var gratuity = Sum(SalaryComponentCode.Gratuity);
        var employeePf = Sum(SalaryComponentCode.EmployeePf);

        if (command.AutoDeriveStatutoryComponents)
        {
            employerPf = SalaryCalculator.CalculateAnnualEmployerPf(basic, command.PfMode, pfRate, rule);
            gratuity = RoundingHelper.RoundRupee((basic + basket) * gratuityRate);
            employeePf = employerPf;

            rows = UpsertDerivedRow(rows, SalaryComponentCode.EmployerPf, "Employer PF", employerPf);
            rows = UpsertDerivedRow(rows, SalaryComponentCode.Gratuity, "Gratuity", gratuity);
            rows = UpsertDerivedRow(rows, SalaryComponentCode.EmployeePf, "Employee PF", employeePf);
        }

        var startDate = command.StartDate;
        var endDate = command.EndDate;
        var existing = command.PeriodId > 0
            ? ws.SalaryPeriods.FirstOrDefault(p => p.Id == command.PeriodId)
            : null;
        var effectiveStart = startDate ?? existing?.StartDate ?? taxYear.StartDate;
        var effectiveEnd = endDate ?? existing?.EndDate ?? taxYear.EndDate;
        if (effectiveEnd < effectiveStart)
            return Error.Validation("salary.invalid_dates", "End date must be on or after start date.");

        var period = new PersistedSalaryPeriod(
            Id: command.PeriodId > 0 ? command.PeriodId : 0,
            TaxYear: command.TaxYear,
            EmployerName: string.IsNullOrWhiteSpace(command.EmployerName) ? PlanningDefaults.EmployerName : command.EmployerName.Trim(),
            StartDate: effectiveStart,
            EndDate: effectiveEnd,
            IsPreviousEmployer: command.IsPreviousEmployer ?? existing?.IsPreviousEmployer ?? false,
            PfMode: command.PfMode,
            PfRate: pfRate,
            GratuityRate: gratuityRate,
            MinWageRatio: command.MinWagePercent / 100m,
            ProfessionalTaxAnnual: command.ProfessionalTaxAnnual,
            Basic: basic,
            Basket: basket,
            Hra: hra,
            EmployerPf: employerPf,
            Gratuity: gratuity,
            EmployerNps: employerNps,
            EmployeePf: employeePf,
            OtherCash: otherCash,
            Superannuation: superannuation);

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var periodId = await salaryPeriods.SaveAsync(period, ct).ConfigureAwait(false);
            await componentRepo.ReplaceForPeriodAsync(periodId, rows, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        var evaluated = await evaluator.EvaluateAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        return evaluated.Result.SalarySummary;
    }

    private static List<PersistedSalaryComponent> UpsertDerivedRow(
        List<PersistedSalaryComponent> rows,
        SalaryComponentCode code,
        string defaultLabel,
        decimal amount)
    {
        var idx = rows.FindIndex(r => r.Code == code);
        if (idx >= 0)
        {
            rows[idx] = rows[idx] with { AnnualAmount = amount };
            // If user had duplicate rows of the same derived code, zero extras so the total matches exactly.
            for (var i = idx + 1; i < rows.Count; i++)
            {
                if (rows[i].Code == code)
                    rows[i] = rows[i] with { AnnualAmount = 0m };
            }
        }
        else
        {
            rows.Add(new PersistedSalaryComponent(0, 0, code, defaultLabel, amount, rows.Count));
        }
        return rows;
    }
}

public sealed record SaveSalaryProfileCommand(
    string TaxYear,
    long PeriodId,
    string EmployerName,
    decimal Basic,
    decimal Basket,
    decimal Hra,
    decimal EmployerPf,
    decimal Gratuity,
    decimal EmployerNps,
    decimal EmployeePf,
    decimal OtherCash,
    decimal Superannuation,
    decimal ProfessionalTaxAnnual,
    PfCalculationMode PfMode,
    decimal PfRatePercent,
    decimal GratuityRatePercent,
    decimal MinWagePercent,
    bool AutoDeriveStatutoryComponents) : ICommand<Result<SalarySummary>>;

/// <summary>Upserts the current employer's salary structure, optionally deriving PF and gratuity from the rates.</summary>
public sealed class SaveSalaryProfileHandler(WorkspaceEvaluator evaluator, ISalaryPeriodRepository salaryPeriods)
    : ICommandHandler<SaveSalaryProfileCommand, Result<SalarySummary>>
{
    public async Task<Result<SalarySummary>> HandleAsync(SaveSalaryProfileCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var ws = await evaluator.LoadAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        var rule = evaluator.ResolveRule(ws);
        var taxYear = TaxYear.Parse(command.TaxYear);

        var pfRate = command.PfRatePercent / 100m;
        var gratuityRate = command.GratuityRatePercent / 100m;
        var employerPf = command.AutoDeriveStatutoryComponents
            ? SalaryCalculator.CalculateAnnualEmployerPf(command.Basic, command.PfMode, pfRate, rule)
            : command.EmployerPf;
        var gratuity = command.AutoDeriveStatutoryComponents
            ? RoundingHelper.RoundRupee((command.Basic + command.Basket) * gratuityRate)
            : command.Gratuity;
        var employeePf = command.AutoDeriveStatutoryComponents ? employerPf : command.EmployeePf;

        var existing = ws.SalaryPeriods.FirstOrDefault();
        await salaryPeriods.SaveAsync(new PersistedSalaryPeriod(
            Id: command.PeriodId > 0 ? command.PeriodId : (existing?.Id ?? 0),
            TaxYear: command.TaxYear,
            EmployerName: string.IsNullOrWhiteSpace(command.EmployerName) ? PlanningDefaults.EmployerName : command.EmployerName.Trim(),
            StartDate: existing?.StartDate ?? taxYear.StartDate,
            EndDate: existing?.EndDate ?? taxYear.EndDate,
            IsPreviousEmployer: false,
            PfMode: command.PfMode,
            PfRate: pfRate,
            GratuityRate: gratuityRate,
            MinWageRatio: command.MinWagePercent / 100m,
            ProfessionalTaxAnnual: command.ProfessionalTaxAnnual,
            Basic: command.Basic,
            Basket: command.Basket,
            Hra: command.Hra,
            EmployerPf: employerPf,
            Gratuity: gratuity,
            EmployerNps: command.EmployerNps,
            EmployeePf: employeePf,
            OtherCash: command.OtherCash,
            Superannuation: command.Superannuation), cancellationToken).ConfigureAwait(false);

        var evaluated = await evaluator.EvaluateAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        return evaluated.Result.SalarySummary;
    }
}
