using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>JSON backup format v2 (reads v1 backups too) with optional AES-256-GCM + PBKDF2 encryption.</summary>
internal sealed class BackupCodec : IBackupCodec
{
    private const int Pbkdf2Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    public string Encode(BackupContent content, DateTimeOffset exportedAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        var envelope = new BackupEnvelope(
            3, exportedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), "TaxPlanner.Web", HashV3(content),
            content.Settings, content.SalaryPeriods, content.RentPeriods, content.Deductions, content.TaxPayments,
            content.ConsultingReceipts ?? [], content.ConsultingExpenses ?? [], content.ConsultingSettings,
        content.CapitalGainLots ?? [], content.OtherIncomeEntries ?? [], content.Attachments ?? [], content.Profile);
        return JsonSerializer.Serialize(envelope, StorageJson.Options);
    }

    public string EncodeEncrypted(BackupContent content, string passphrase, DateTimeOffset exportedAt)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        var plaintext = Encoding.UTF8.GetBytes(Encode(content, exportedAt));
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var tag = new byte[TagBytes];
        var ciphertext = new byte[plaintext.Length];
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);

        using (var aes = new AesGcm(key, TagBytes))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        var envelope = new EncryptedBackupEnvelope(
            Format: "TaxPlanner.EncryptedBackup",
            Version: 1,
            SaltBase64: Convert.ToBase64String(salt),
            NonceBase64: Convert.ToBase64String(nonce),
            TagBase64: Convert.ToBase64String(tag),
            CiphertextBase64: Convert.ToBase64String(ciphertext));
        return JsonSerializer.Serialize(envelope, StorageJson.Options);
    }

    public Result<BackupContent> Decode(string json) => Decode(json, passphrase: null);

    public Result<BackupContent> Decode(string json, string? passphrase)
    {
        if (json.Contains("\"TaxPlanner.EncryptedBackup\"", StringComparison.Ordinal))
        {
            if (string.IsNullOrEmpty(passphrase))
                return Error.Validation("backup.passphrase_required", "This backup is encrypted. Enter the passphrase to restore it.");

            try
            {
                var enc = JsonSerializer.Deserialize<EncryptedBackupEnvelope>(json, StorageJson.Options);
                if (enc is null)
                    return Error.Validation("backup.invalid", "Invalid encrypted backup envelope.");

                var salt = Convert.FromBase64String(enc.SaltBase64);
                var nonce = Convert.FromBase64String(enc.NonceBase64);
                var tag = Convert.FromBase64String(enc.TagBase64);
                var ciphertext = Convert.FromBase64String(enc.CiphertextBase64);
                var plaintext = new byte[ciphertext.Length];
                var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);

                using (var aes = new AesGcm(key, TagBytes))
                {
                    aes.Decrypt(nonce, ciphertext, tag, plaintext);
                }

                json = Encoding.UTF8.GetString(plaintext);
            }
            catch (CryptographicException)
            {
                return Error.Validation("backup.decrypt_failed", "Could not decrypt backup — wrong passphrase or corrupted file.");
            }
            catch (Exception ex) when (ex is JsonException or FormatException)
            {
                return Error.Validation("backup.invalid_encrypted", $"Invalid encrypted backup: {ex.Message}");
            }
        }

        BackupEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<BackupEnvelope>(json, StorageJson.Options);
        }
        catch (JsonException ex)
        {
            return Error.Validation("backup.invalid_json", $"Backup file is not valid JSON: {ex.Message}");
        }

        if (envelope?.Settings is null)
            return Error.Validation("backup.invalid", "Invalid backup file.");

        var content = new BackupContent(
            envelope.Settings,
            envelope.SalaryPeriods ?? [],
            envelope.RentPeriods ?? [],
            envelope.Deductions ?? [],
            envelope.TaxPayments ?? [],
            envelope.ConsultingReceipts ?? [],
            envelope.ConsultingExpenses ?? [],
            envelope.ConsultingSettings,
            envelope.CapitalGainLots ?? [],
            envelope.OtherIncomeEntries ?? [],
        envelope.Attachments ?? [],
            envelope.Profile);

        var expectedHash = envelope.SchemaVersion <= 1 ? HashV1(content)
            : envelope.SchemaVersion == 2 ? HashV2(content)
            : HashV3(content);
        return string.Equals(expectedHash, envelope.IntegritySha256, StringComparison.OrdinalIgnoreCase)
            ? content
            : Error.Validation("backup.integrity", "Backup integrity hash check failed.");
    }

    private static string HashV1(BackupContent c)
    {
        var core = JsonSerializer.Serialize(new { c.Settings, c.SalaryPeriods, c.RentPeriods, c.Deductions, c.TaxPayments }, StorageJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(core)));
    }

    private static string HashV2(BackupContent c)
    {
        var core = JsonSerializer.Serialize(new
        {
            c.Settings,
            c.SalaryPeriods,
            c.RentPeriods,
            c.Deductions,
            c.TaxPayments,
            ConsultingReceipts = c.ConsultingReceipts ?? [],
            ConsultingExpenses = c.ConsultingExpenses ?? [],
            c.ConsultingSettings,
            CapitalGainLots = c.CapitalGainLots ?? [],
            OtherIncomeEntries = c.OtherIncomeEntries ?? [],
            Attachments = c.Attachments ?? [],
        }, StorageJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(core)));
    }

    private static string HashV3(BackupContent c)
    {
        var core = JsonSerializer.Serialize(new
        {
            c.Settings,
            c.SalaryPeriods,
            c.RentPeriods,
            c.Deductions,
            c.TaxPayments,
            ConsultingReceipts = c.ConsultingReceipts ?? [],
            ConsultingExpenses = c.ConsultingExpenses ?? [],
            c.ConsultingSettings,
            CapitalGainLots = c.CapitalGainLots ?? [],
            OtherIncomeEntries = c.OtherIncomeEntries ?? [],
            Attachments = c.Attachments ?? [],
            c.Profile,
        }, StorageJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(core)));
    }

    private sealed record EncryptedBackupEnvelope(
        string Format,
        int Version,
        string SaltBase64,
        string NonceBase64,
        string TagBase64,
        string CiphertextBase64);
}

internal sealed class DataStoreInfo(DataStoreOptions store) : IDataStoreInfo
{
    public string DatabasePath => store.DatabasePath;
}
