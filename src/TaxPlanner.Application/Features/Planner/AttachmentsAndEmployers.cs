using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Features.Planner;

public sealed record UploadAttachmentCommand(
    string TaxYear,
    AttachmentCategory Category,
    long OwnerId,
    string FileName,
    string? ContentType,
    byte[] Content) : ICommand<Result<PersistedAttachment>>
{
    /// <summary>Private local proof files are capped at 10 MB.</summary>
    public const long MaxBytes = 10 * 1024 * 1024;
}

public sealed class UploadAttachmentHandler(IAttachmentRepository attachments) : ICommandHandler<UploadAttachmentCommand, Result<PersistedAttachment>>
{
    public async Task<Result<PersistedAttachment>> HandleAsync(UploadAttachmentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Content is null || command.Content.Length == 0)
            return Error.Validation("attachment.empty", "Select a file to upload.");
        if (command.Content.LongLength > UploadAttachmentCommand.MaxBytes)
            return Error.Validation("attachment.too_large", "Attachment exceeds the 10 MB local limit.");

        return await attachments.SaveAsync(
            command.TaxYear, command.Category, command.OwnerId, command.FileName,
            string.IsNullOrWhiteSpace(command.ContentType) ? "application/octet-stream" : command.ContentType,
            command.Content, cancellationToken).ConfigureAwait(false);
    }
}

public sealed record GetAttachmentQuery(long Id) : IQuery<(PersistedAttachment Meta, byte[] Bytes)?>;

public sealed class GetAttachmentHandler(IAttachmentRepository attachments) : IQueryHandler<GetAttachmentQuery, (PersistedAttachment Meta, byte[] Bytes)?>
{
    public Task<(PersistedAttachment Meta, byte[] Bytes)?> HandleAsync(GetAttachmentQuery query, CancellationToken cancellationToken = default) =>
        attachments.ReadAsync(query?.Id ?? throw new ArgumentNullException(nameof(query)), cancellationToken);
}

public sealed record DeleteAttachmentCommand(long Id) : ICommand;

public sealed class DeleteAttachmentHandler(IAttachmentRepository attachments) : ICommandHandler<DeleteAttachmentCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteAttachmentCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await attachments.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record AddPreviousEmployerCommand(
    string TaxYear,
    string EmployerName,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Basic,
    decimal Basket,
    decimal Hra,
    decimal ProfessionalTaxAnnual,
    long Id = 0) : ICommand;

public sealed class AddPreviousEmployerHandler(ISalaryPeriodRepository salaryPeriods) : ICommandHandler<AddPreviousEmployerCommand, Result>
{
    public async Task<Result> HandleAsync(AddPreviousEmployerCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.EmployerName) || command.EndDate < command.StartDate)
            return Error.Validation("employer.invalid", "Provide a valid previous employer name and date range.");

        PersistedSalaryPeriod? existing = null;
        if (command.Id > 0)
        {
            var list = await salaryPeriods.ListAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
            existing = list.FirstOrDefault(p => p.Id == command.Id);
        }

        var updated = existing is not null
            ? existing with
            {
                EmployerName = command.EmployerName.Trim(),
                StartDate = command.StartDate,
                EndDate = command.EndDate,
                Basic = command.Basic,
                Basket = command.Basket,
                Hra = command.Hra,
                ProfessionalTaxAnnual = command.ProfessionalTaxAnnual,
            }
            : new PersistedSalaryPeriod(
                0, command.TaxYear, command.EmployerName.Trim(),
                command.StartDate, command.EndDate, IsPreviousEmployer: true,
                PfCalculationMode.PercentOfBasic, PlanningDefaults.EmployerPfRate, PlanningDefaults.GratuityRate, PlanningDefaults.MinWageRatio,
                command.ProfessionalTaxAnnual, command.Basic, command.Basket, command.Hra, 0m, 0m, 0m, 0m, 0m, 0m);

        await salaryPeriods.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record DeleteSalaryPeriodCommand(long Id) : ICommand;

public sealed class DeleteSalaryPeriodHandler(ISalaryPeriodRepository salaryPeriods) : ICommandHandler<DeleteSalaryPeriodCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteSalaryPeriodCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await salaryPeriods.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}