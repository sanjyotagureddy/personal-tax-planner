using System.Security.Cryptography;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

/// <summary>Stores proof files under the private data directory with metadata rows; file and row are kept consistent.</summary>
internal sealed class AttachmentRepository(DbSession db, DataStoreOptions store, TimeProvider clock) : IAttachmentRepository
{
    private const string Select = """
        SELECT id, tax_year, owner_type, owner_id, original_file_name, stored_file_name, content_type, size_bytes, sha256, uploaded_at_utc
        FROM attachments
        """;

    public async Task<List<PersistedAttachment>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>($"{Select} WHERE tax_year = @taxYear ORDER BY id DESC", new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => r.ToRecord())];
    }

    public async Task<PersistedAttachment> SaveAsync(
        string taxYear, AttachmentCategory category, long ownerId, string originalFileName, string contentType, byte[] content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var safeOriginal = Path.GetFileName(string.IsNullOrWhiteSpace(originalFileName) ? "proof.bin" : originalFileName);
        var storedName = $"{Guid.NewGuid():N}{Path.GetExtension(safeOriginal)}";
        var finalPath = Path.Combine(store.AttachmentsDirectory, storedName);
        var tempPath = finalPath + ".tmp";
        var effectiveContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType;
        var sha = Convert.ToHexString(SHA256.HashData(content));
        var now = StorageFormat.Timestamp(clock);

        // Temp file → row inside a transaction → move into place → commit. Any failure leaves neither file nor row.
        await File.WriteAllBytesAsync(tempPath, content, cancellationToken).ConfigureAwait(false);
        try
        {
            var id = await db.ExecuteInTransactionAsync(async ct =>
            {
                var newId = await db.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO attachments (tax_year, owner_type, owner_id, original_file_name, stored_file_name, content_type, size_bytes, sha256, uploaded_at_utc)
                    VALUES (@taxYear, @ownerType, @ownerId, @safeOriginal, @storedName, @effectiveContentType, @size, @sha, @now);
                    SELECT last_insert_rowid();
                    """,
                    new { taxYear, ownerType = StorageCodes.ToCode(category), ownerId, safeOriginal, storedName, effectiveContentType, size = content.LongLength, sha, now },
                    ct).ConfigureAwait(false);
                File.Move(tempPath, finalPath);
                return newId;
            }, cancellationToken).ConfigureAwait(false);

            return new PersistedAttachment(id, taxYear, category, ownerId, safeOriginal, storedName, effectiveContentType, content.LongLength, sha, now);
        }
        catch
        {
            TryDelete(tempPath);
            TryDelete(finalPath);
            throw;
        }
    }

    public async Task<(PersistedAttachment Meta, byte[] Bytes)?> ReadAsync(long id, CancellationToken cancellationToken = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>($"{Select} WHERE id = @id", new { id }, cancellationToken).ConfigureAwait(false);
        if (row is null)
            return null;

        var path = PathFor(row.StoredFileName);
        return File.Exists(path)
            ? (row.ToRecord(), await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false))
            : null;
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var stored = await db.QuerySingleOrDefaultAsync<string>("SELECT stored_file_name FROM attachments WHERE id = @id", new { id }, cancellationToken).ConfigureAwait(false);
        await db.ExecuteAsync("DELETE FROM attachments WHERE id = @id", new { id }, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(stored))
            TryDelete(PathFor(stored));
    }

    public void PurgeFiles(IEnumerable<string> storedFileNames)
    {
        ArgumentNullException.ThrowIfNull(storedFileNames);
        foreach (var name in storedFileNames)
            TryDelete(PathFor(name));
    }

    private string PathFor(string storedFileName) => Path.Combine(store.AttachmentsDirectory, Path.GetFileName(storedFileName));

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: an unreferenced file left behind is harmless.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string OwnerType { get; set; } = "";
        public long OwnerId { get; set; }
        public string OriginalFileName { get; set; } = "";
        public string StoredFileName { get; set; } = "";
        public string ContentType { get; set; } = "";
        public long SizeBytes { get; set; }
        public string Sha256 { get; set; } = "";
        public string UploadedAtUtc { get; set; } = "";

        public PersistedAttachment ToRecord() => new(
            Id, TaxYear, StorageCodes.Parse(OwnerType, AttachmentCategory.General), OwnerId,
            OriginalFileName, StoredFileName, ContentType, SizeBytes, Sha256, UploadedAtUtc);
    }
}