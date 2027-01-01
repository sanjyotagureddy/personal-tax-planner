using System.Globalization;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;

namespace TaxPlanner.Application.Features.Backup;

public sealed record BackupFile(string FileName, string Json);

public sealed record BackupVerificationSummary(
    string TaxYear,
    bool WasEncrypted,
    int SalaryPeriodCount,
    int RentPeriodCount,
    int DeductionCount,
    int TaxPaymentCount,
    int ConsultingReceiptCount,
    int CapitalGainLotCount,
    int OtherIncomeCount,
    int AttachmentCount,
    bool IncludesProfile);

public sealed record VerifiedBackupResult(
    BackupVerificationSummary Summary,
    string NormalizedPlainEnvelopeJson);

public sealed record VerifyBackupQuery(string Json, string? Passphrase = null) : IQuery<Result<VerifiedBackupResult>>;

/// <summary>Decrypts (if needed) and verifies the backup integrity hash without modifying the database.</summary>
public sealed class VerifyBackupHandler(IBackupCodec codec, TimeProvider clock)
    : IQueryHandler<VerifyBackupQuery, Result<VerifiedBackupResult>>
{
    public Task<Result<VerifiedBackupResult>> HandleAsync(VerifyBackupQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var wasEncrypted = !string.IsNullOrEmpty(query.Passphrase);
        var decoded = wasEncrypted
            ? codec.Decode(query.Json, query.Passphrase!)
            : codec.Decode(query.Json);
        if (decoded.IsFailure)
        {
            return Task.FromResult<Result<VerifiedBackupResult>>(decoded.Error!);
        }

        var c = decoded.Value;
        var summary = new BackupVerificationSummary(
            TaxYear: c.Settings.TaxYear,
            WasEncrypted: wasEncrypted,
            SalaryPeriodCount: c.SalaryPeriods.Count,
            RentPeriodCount: c.RentPeriods.Count,
            DeductionCount: c.Deductions.Count,
            TaxPaymentCount: c.TaxPayments.Count,
            ConsultingReceiptCount: c.ConsultingReceipts?.Count ?? 0,
            CapitalGainLotCount: c.CapitalGainLots?.Count ?? 0,
            OtherIncomeCount: c.OtherIncomeEntries?.Count ?? 0,
            AttachmentCount: c.Attachments?.Count ?? 0,
            IncludesProfile: c.Profile is not null);
        var normalizedJson = codec.Encode(c, clock.GetUtcNow());
        return Task.FromResult(Result<VerifiedBackupResult>.Success(new VerifiedBackupResult(summary, normalizedJson)));
    }
}

public sealed record ExportBackupQuery(string TaxYear, string? Passphrase = null) : IQuery<BackupFile>;

public sealed class ExportBackupHandler(
    WorkspaceEvaluator evaluator,
    IAttachmentRepository attachments,
    IBackupCodec codec,
    TimeProvider clock) : IQueryHandler<ExportBackupQuery, BackupFile>
{
    public async Task<BackupFile> HandleAsync(ExportBackupQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var ws = await evaluator.LoadAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var attachmentEntries = new List<AttachmentBackupEntry>();
        foreach (var meta in await attachments.ListAsync(query.TaxYear, cancellationToken).ConfigureAwait(false))
        {
            var data = await attachments.ReadAsync(meta.Id, cancellationToken).ConfigureAwait(false);
            if (data is { Bytes: var bytes })
            {
                attachmentEntries.Add(new AttachmentBackupEntry(
                    meta.OwnerType, meta.OwnerId, meta.OriginalFileName, meta.ContentType, Convert.ToBase64String(bytes)));
            }
        }

        var content = new BackupContent(
            ws.Settings, ws.SalaryPeriods, ws.RentPeriods, ws.Deductions, ws.TaxPayments,
            ws.ConsultingReceipts, ws.ConsultingExpenses, ws.ConsultingSettings,
            ws.CapitalGainLots, ws.OtherIncomeEntries, attachmentEntries, ws.Profile);
        var now = clock.GetUtcNow();
        var isEncrypted = !string.IsNullOrEmpty(query.Passphrase);
        var json = isEncrypted
            ? codec.EncodeEncrypted(content, query.Passphrase!, now)
            : codec.Encode(content, now);
        var suffix = isEncrypted ? "-encrypted" : string.Empty;
        return new BackupFile(string.Create(CultureInfo.InvariantCulture, $"taxplanner-backup-{query.TaxYear}{suffix}-{now:yyyyMMdd}.json"), json);
    }
}

public sealed record RestoreBackupCommand(string Json, string? Passphrase = null) : ICommand;

/// <summary>Verifies optional encryption and integrity hash, then replaces the tax year's data (including attachments) in one transaction.</summary>
public sealed class RestoreBackupHandler(
    IBackupCodec codec,
    IUnitOfWork unitOfWork,
    ITaxYearDataRepository taxYearData,
    ITaxYearSettingsRepository settings,
    ISalaryPeriodRepository salaryPeriods,
    IRentPeriodRepository rentPeriods,
    IDeductionRepository deductions,
    ITaxPaymentRepository taxPayments,
    IAttachmentRepository attachments,
    IConsultingReceiptRepository consultingReceipts,
    IConsultingExpenseRepository consultingExpenses,
    IConsultingSettingsRepository consultingSettings,
    ICapitalGainLotRepository capitalGainLots,
    IOtherIncomeRepository otherIncome,
    ITaxpayerProfileRepository profileRepository) : ICommandHandler<RestoreBackupCommand, Result>
{
    public async Task<Result> HandleAsync(RestoreBackupCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var decoded = string.IsNullOrEmpty(command.Passphrase)
            ? codec.Decode(command.Json)
            : codec.Decode(command.Json, command.Passphrase);
        if (decoded.IsFailure)
        {
            return decoded.Error!;
        }

        var content = decoded.Value;
        var removedFiles = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var files = await taxYearData.DeleteAllAsync(content.Settings.TaxYear, ct).ConfigureAwait(false);
            await settings.SaveAsync(content.Settings, ct).ConfigureAwait(false);
            foreach (var p in content.SalaryPeriods)
            {
                await salaryPeriods.SaveAsync(p with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var r in content.RentPeriods)
            {
                await rentPeriods.SaveAsync(r with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var d in content.Deductions)
            {
                await deductions.SaveAsync(d with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var t in content.TaxPayments)
            {
                await taxPayments.SaveAsync(t with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var r in content.ConsultingReceipts ?? [])
            {
                await consultingReceipts.SaveAsync(r with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var e in content.ConsultingExpenses ?? [])
            {
                await consultingExpenses.SaveAsync(e with { Id = 0 }, ct).ConfigureAwait(false);
            }

            if (content.ConsultingSettings is { } cs)
            {
                await consultingSettings.SaveAsync(content.Settings.TaxYear, cs, ct).ConfigureAwait(false);
            }

            if (content.Profile is { } prof)
            {
                await profileRepository.SaveAsync(prof, ct).ConfigureAwait(false);
            }

            foreach (var l in content.CapitalGainLots ?? [])
            {
                await capitalGainLots.SaveAsync(l with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var o in content.OtherIncomeEntries ?? [])
            {
                await otherIncome.SaveAsync(o with { Id = 0 }, ct).ConfigureAwait(false);
            }

            foreach (var a in content.Attachments ?? [])
            {
                await attachments.SaveAsync(
                    content.Settings.TaxYear, a.OwnerType, a.OwnerId, a.OriginalFileName,
                    a.ContentType, Convert.FromBase64String(a.Base64Content), ct).ConfigureAwait(false);
            }
            return files;
        }, cancellationToken).ConfigureAwait(false);

        attachments.PurgeFiles(removedFiles);
        return Result.Success();
    }
}

public sealed record ResetTaxYearCommand(string TaxYear) : ICommand;

public sealed class ResetTaxYearHandler(IUnitOfWork unitOfWork, ITaxYearDataRepository taxYearData, IAttachmentRepository attachments)
    : ICommandHandler<ResetTaxYearCommand, Result>
{
    public async Task<Result> HandleAsync(ResetTaxYearCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var removedFiles = await unitOfWork.ExecuteInTransactionAsync(
            ct => taxYearData.DeleteAllAsync(command.TaxYear, ct), cancellationToken).ConfigureAwait(false);
        attachments.PurgeFiles(removedFiles);
        return Result.Success();
    }
}
