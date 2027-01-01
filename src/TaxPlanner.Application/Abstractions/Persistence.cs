using TaxPlanner.Domain;

namespace TaxPlanner.Application.Abstractions;

// Persistence ports implemented by TaxPlanner.Infrastructure. All operations share the scoped unit of work.

public interface ITaxYearSettingsRepository
{
    Task<TaxYearSettings?> FindAsync(string taxYear, CancellationToken cancellationToken = default);

    Task SaveAsync(TaxYearSettings settings, CancellationToken cancellationToken = default);
}

public interface IAppSettingsRepository
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);
}

public interface ISalaryPeriodRepository
{
    Task<List<PersistedSalaryPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    Task<long> SaveAsync(PersistedSalaryPeriod period, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface ISalaryComponentRepository
{
    Task<List<PersistedSalaryComponent>> ListByPeriodAsync(long salaryPeriodId, CancellationToken cancellationToken = default);

    Task ReplaceForPeriodAsync(long salaryPeriodId, IReadOnlyList<PersistedSalaryComponent> components, CancellationToken cancellationToken = default);
}

public interface IRentPeriodRepository
{
    Task<List<PersistedRentPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    Task<long> SaveAsync(PersistedRentPeriod period, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface IDeductionRepository
{
    Task<List<PersistedDeduction>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    Task<PersistedDeduction?> FindAsync(long id, CancellationToken cancellationToken = default);

    Task<long> SaveAsync(PersistedDeduction deduction, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task DeleteByCategoriesAsync(string taxYear, IReadOnlyCollection<DeductionCategory> categories, CancellationToken cancellationToken = default);
}

public interface ITaxPaymentRepository
{
    Task<List<PersistedTaxPayment>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    Task<long> SaveAsync(PersistedTaxPayment payment, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task DeleteByTypeAndNoteAsync(string taxYear, TaxPaymentType type, string note, CancellationToken cancellationToken = default);
}

public interface IScenarioRepository
{
    Task<List<PersistedScenario>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    Task<PersistedScenario?> FindAsync(long id, CancellationToken cancellationToken = default);

    Task<long> SaveAsync(PersistedScenario scenario, CancellationToken cancellationToken = default);

    Task RenameAsync(long id, string name, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface IAttachmentRepository
{
    Task<List<PersistedAttachment>> ListAsync(string taxYear, CancellationToken cancellationToken = default);

    /// <summary>Stores the file and its metadata atomically.</summary>
    Task<PersistedAttachment> SaveAsync(string taxYear, AttachmentCategory category, long ownerId, string originalFileName, string contentType, byte[] content, CancellationToken cancellationToken = default);

    Task<(PersistedAttachment Meta, byte[] Bytes)?> ReadAsync(long id, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Best-effort removal of stored files whose rows were already deleted (call after commit).</summary>
    void PurgeFiles(IEnumerable<string> storedFileNames);
}

public interface IRecommendationStatusRepository
{
    Task<Dictionary<string, RecommendationStatus>> LoadAsync(string taxYear, CancellationToken cancellationToken = default);

    Task SaveAsync(string taxYear, string ruleKey, RecommendationStatus status, CancellationToken cancellationToken = default);
}

public interface ISnapshotRepository
{
    Task<List<PersistedSnapshot>> ListRecentAsync(string taxYear, int limit = 10, CancellationToken cancellationToken = default);

    Task AddAsync(string taxYear, RegimeTaxResult result, string ruleVersionId, CancellationToken cancellationToken = default);
}

public interface ITaxYearDataRepository
{
    /// <summary>Deletes every record of a tax year (settings excluded) and returns stored attachment file names to purge after commit.</summary>
    Task<IReadOnlyList<string>> DeleteAllAsync(string taxYear, CancellationToken cancellationToken = default);
}

public interface IConsultingReceiptRepository
{
    Task<List<PersistedConsultingReceipt>> ListAsync(string taxYear, CancellationToken cancellationToken = default);
    Task<long> SaveAsync(PersistedConsultingReceipt receipt, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface IConsultingExpenseRepository
{
    Task<List<PersistedConsultingExpense>> ListAsync(string taxYear, CancellationToken cancellationToken = default);
    Task<long> SaveAsync(PersistedConsultingExpense expense, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface IConsultingSettingsRepository
{
    Task<ConsultingSettings> GetAsync(string taxYear, CancellationToken cancellationToken = default);
    Task SaveAsync(string taxYear, ConsultingSettings settings, CancellationToken cancellationToken = default);
}

public interface ICapitalGainLotRepository
{
    Task<List<PersistedCapitalGainLot>> ListAsync(string taxYear, CancellationToken cancellationToken = default);
    Task<long> SaveAsync(PersistedCapitalGainLot lot, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface IOtherIncomeRepository
{
    Task<List<PersistedOtherIncome>> ListAsync(string taxYear, CancellationToken cancellationToken = default);
    Task<long> SaveAsync(PersistedOtherIncome entry, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public interface ITaxpayerProfileRepository
{
    Task<TaxpayerProfile> GetAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(TaxpayerProfile profile, CancellationToken cancellationToken = default);
}

/// <summary>Serializes backups (optionally AES-256-GCM encrypted) and verifies their integrity hash.</summary>
public interface IBackupCodec
{
    string Encode(BackupContent content, DateTimeOffset exportedAt);

    string EncodeEncrypted(BackupContent content, string passphrase, DateTimeOffset exportedAt);

    Result<BackupContent> Decode(string json);

    Result<BackupContent> Decode(string json, string? passphrase);
}

public interface IDataStoreInfo
{
    string DatabasePath { get; }
}
