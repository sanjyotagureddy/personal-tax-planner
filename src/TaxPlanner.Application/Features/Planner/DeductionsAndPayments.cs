using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Application.Features.Planner;

public sealed record AddDeductionCommand(
    string TaxYear,
    DeductionCategory Category,
    decimal AmountPaid,
    decimal EligibleAmount,
    bool IsSenior,
    PlanningStatus PlanningStatus,
    ProofStatus ProofStatus,
    string? Note,
    long Id = 0) : ICommand;

public sealed class AddDeductionHandler(IDeductionRepository deductions) : ICommandHandler<AddDeductionCommand, Result>
{
    public async Task<Result> HandleAsync(AddDeductionCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var eligible = command.EligibleAmount > 0m ? command.EligibleAmount : command.AmountPaid;
        await deductions.SaveAsync(new PersistedDeduction(
            command.Id, command.TaxYear, command.Category,
            Math.Max(0m, command.AmountPaid), Math.Max(0m, eligible), command.IsSenior,
            command.PlanningStatus, command.ProofStatus, command.Note ?? string.Empty), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record UpdateDeductionStatusCommand(long Id, ProofStatus ProofStatus, PlanningStatus PlanningStatus) : ICommand;

public sealed class UpdateDeductionStatusHandler(IDeductionRepository deductions) : ICommandHandler<UpdateDeductionStatusCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateDeductionStatusCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var existing = await deductions.FindAsync(command.Id, cancellationToken).ConfigureAwait(false);
        if (existing is null)
            return Error.NotFound("deduction.not_found", "Deduction entry no longer exists.");

        await deductions.SaveAsync(existing with { ProofStatus = command.ProofStatus, PlanningStatus = command.PlanningStatus }, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record DeleteDeductionCommand(long Id) : ICommand;

public sealed class DeleteDeductionHandler(IDeductionRepository deductions) : ICommandHandler<DeleteDeductionCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteDeductionCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await deductions.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record AddTaxPaymentCommand(string TaxYear, TaxPaymentType Type, DateOnly Date, decimal Amount, string? Notes, long Id = 0, long? EmployerPeriodId = null) : ICommand;

public sealed class AddTaxPaymentHandler(ITaxPaymentRepository taxPayments) : ICommandHandler<AddTaxPaymentCommand, Result>
{
    public async Task<Result> HandleAsync(AddTaxPaymentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Amount < 0m || (command.Id == 0 && command.Amount <= 0m))
            return Error.Validation("payment.amount", "Payment amount must be positive.");

        await taxPayments.SaveAsync(new PersistedTaxPayment(command.Id, command.TaxYear, command.EmployerPeriodId, command.Type, command.Date, command.Amount, command.Notes ?? string.Empty), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record DeleteTaxPaymentCommand(long Id) : ICommand;

public sealed class DeleteTaxPaymentHandler(ITaxPaymentRepository taxPayments) : ICommandHandler<DeleteTaxPaymentCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteTaxPaymentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await taxPayments.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record SetSuggestionStatusCommand(string TaxYear, string RuleKey, RecommendationStatus Status) : ICommand;

public sealed class SetSuggestionStatusHandler(IRecommendationStatusRepository statuses) : ICommandHandler<SetSuggestionStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetSuggestionStatusCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.RuleKey))
            return Error.Validation("suggestion.key", "Suggestion key is required.");

        await statuses.SaveAsync(command.TaxYear, command.RuleKey, command.Status, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}