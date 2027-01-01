using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Backup;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class EncryptedBackupTests : IAsyncLifetime
{
    private const string TaxYear = "2026-27";
    private TestHost _host = null!;

    public async Task InitializeAsync() =>
        _host = await TestHost.StartAsync(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task EncryptedBackup_RoundTripsDataAndAttachments_AndRejectsWrongPassphrase()
    {
        await _host.SendAsync(new SaveConsultingReceiptCommand(
            TaxYear, "Acme Ltd", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 10),
            500_000m, 90_000m, 50_000m, ReceiptMode.BankTransfer, GstSupplyType.Domestic, "inv-1"));
        await _host.SendAsync(new SaveOtherIncomeCommand(
            TaxYear, OtherIncomeType.SavingsInterest, new DateOnly(2026, 6, 30), 8_500m, 0m, "HDFC SB"));

        var payload = Encoding.UTF8.GetBytes("synthetic-proof-pdf-bytes");
        await _host.InScopeAsync(sp => sp.GetRequiredService<IAttachmentRepository>().SaveAsync(
            TaxYear, AttachmentCategory.Sec123, 0, "receipt.txt", "text/plain", payload));

        var exported = await _host.QueryAsync(new ExportBackupQuery(TaxYear, "s3cr3t-pass"));
        Assert.Contains("TaxPlanner.EncryptedBackup", exported.Json, StringComparison.Ordinal);

        // Wrong passphrase must fail cleanly without touching existing data
        var wrong = await _host.SendAsync(new RestoreBackupCommand(exported.Json, "wrong-pass"));
        Assert.True(wrong.IsFailure);
        Assert.Equal("backup.decrypt_failed", wrong.Error!.Code);

        // Wipe and restore with right passphrase
        await _host.SendAsync(new ResetTaxYearCommand(TaxYear));
        Assert.Empty((await _host.QueryAsync(new GetIncomeQuery(TaxYear))).Receipts);

        var ok = await _host.SendAsync(new RestoreBackupCommand(exported.Json, "s3cr3t-pass"));
        Assert.True(ok.IsSuccess);

        var restored = await _host.QueryAsync(new GetIncomeQuery(TaxYear));
        Assert.Single(restored.Receipts);
        Assert.Equal(500_000m, restored.Receipts[0].AmountBeforeGst);
        Assert.Single(restored.OtherIncomeEntries);

        var restoredAttachments = await _host.InScopeAsync(sp => sp.GetRequiredService<IAttachmentRepository>().ListAsync(TaxYear));
        Assert.Single(restoredAttachments);
        var readBack = await _host.InScopeAsync(sp => sp.GetRequiredService<IAttachmentRepository>().ReadAsync(restoredAttachments[0].Id));
        Assert.NotNull(readBack);
        Assert.Equal(payload, readBack!.Value.Bytes);
    }
}
