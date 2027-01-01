using TaxPlanner.Application;
using TaxPlanner.Application.Features.Backup;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Application.Features.Profile;
using TaxPlanner.Application.Features.Salary;
using TaxPlanner.Application.Features.Tax;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class ProfileAndScopeTests : IAsyncLifetime
{
    private const string TaxYear = "2026-27";
    private TestHost _host = null!;

    public async Task InitializeAsync() =>
        _host = await TestHost.StartAsync(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Profile_PersistsAcrossCalls_AndSimulationScopeTogglesSourcesWithoutDeletingData()
    {
        await _host.SendAsync(new UpdateTaxpayerProfileCommand(new TaxpayerProfile(
            DisplayName: "Alex",
            IsResident: true,
            AgeBracket: AgeBracket.Under60,
            IsGovernmentEmployer: false,
            DefaultCity: "Bengaluru",
            IsGstRegistered: true,
            IsQrmpFiler: true,
            IsSpecialCategoryState: false,
            HasOptedOutToOldRegime: true,
            HasUsedOneTimeSwitchBack: false)));

        var profile = await _host.QueryAsync(new GetTaxpayerProfileQuery());
        Assert.Equal("Alex", profile.DisplayName);
        Assert.True(profile.IsGstRegistered);
        Assert.True(profile.HasOptedOutToOldRegime);

        await _host.SendAsync(new SaveSalaryProfileCommand(
            TaxYear, 0, "Tech Co",
            Basic: 1_200_000m, Basket: 600_000m, Hra: 600_000m,
            EmployerPf: 144_000m, Gratuity: 86_580m, EmployerNps: 0m, EmployeePf: 144_000m,
            OtherCash: 0m, Superannuation: 0m, ProfessionalTaxAnnual: 2_500m,
            PfMode: PfCalculationMode.PercentOfBasic, PfRatePercent: 12m, GratuityRatePercent: 4.81m, MinWagePercent: 50m,
            AutoDeriveStatutoryComponents: false));

        await _host.SendAsync(new SaveConsultingReceiptCommand(
            TaxYear, "Client A", new DateOnly(2026, 5, 1), null, 2_000_000m, 0m, 200_000m, ReceiptMode.BankTransfer, GstSupplyType.Domestic, null));

        await _host.SendAsync(new SaveCapitalGainLotCommand(
            TaxYear, AssetCategory.ListedEquity, "XYZ", new DateOnly(2026, 4, 1), new DateOnly(2026, 9, 1), 100_000m, 300_000m, null, 0m, 10m, null));

        // All sources included
        var allOn = await _host.QueryAsync(new PreviewWhatIfQuery(new WhatIfPreviewRequest(
            TaxYear, 0m, "Bengaluru", 0m, 0m, 0m, 0m, false, 0m, 0m, 0m, 0m,
            IncludeSalary: true, IncludeConsulting: true, IncludeCapitalGains: true, IncludeOtherIncome: true)));

        // Exclude consulting and capital gains from simulation
        var salaryOnly = await _host.QueryAsync(new PreviewWhatIfQuery(new WhatIfPreviewRequest(
            TaxYear, 0m, "Bengaluru", 0m, 0m, 0m, 0m, false, 0m, 0m, 0m, 0m,
            IncludeSalary: true, IncludeConsulting: false, IncludeCapitalGains: false, IncludeOtherIncome: true)));

        Assert.True(allOn.ActiveSources.HasSalary && allOn.ActiveSources.HasConsulting && allOn.ActiveSources.HasCapitalGains);
        Assert.False(salaryOnly.ActiveSources.HasConsulting);
        Assert.False(salaryOnly.ActiveSources.HasCapitalGains);
        Assert.True(allOn.NewRegime.TotalTaxRounded > salaryOnly.NewRegime.TotalTaxRounded);

        // Saved records remain intact after toggling off
        var income = await _host.QueryAsync(new GetIncomeQuery(TaxYear));
        Assert.Single(income.Receipts);
        Assert.Single(income.CapitalGainLots);
    }

    [Fact]
    public async Task VerifyBackup_ChecksEncryptionAndIntegrityWithoutModifyingDatabase()
    {
        await _host.SendAsync(new SaveConsultingReceiptCommand(
            TaxYear, "Verify Client", new DateOnly(2026, 6, 1), null, 500_000m, 0m, 50_000m, ReceiptMode.BankTransfer, GstSupplyType.Domestic, null));

        var exported = await _host.QueryAsync(new ExportBackupQuery(TaxYear, Passphrase: "strong-passphrase"));

        var wrongPass = await _host.QueryAsync(new VerifyBackupQuery(exported.Json, Passphrase: "wrong"));
        Assert.True(wrongPass.IsFailure);

        var ok = await _host.QueryAsync(new VerifyBackupQuery(exported.Json, Passphrase: "strong-passphrase"));
        Assert.True(ok.IsSuccess);
        Assert.Equal(TaxYear, ok.Value.Summary.TaxYear);
        Assert.True(ok.Value.Summary.WasEncrypted);
        Assert.Equal(1, ok.Value.Summary.ConsultingReceiptCount);
        Assert.True(ok.Value.Summary.IncludesProfile);
    }
}
