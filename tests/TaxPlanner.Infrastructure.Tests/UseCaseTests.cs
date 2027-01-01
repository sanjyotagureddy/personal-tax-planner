using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Backup;
using TaxPlanner.Application.Features.Hra;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Application.Features.Planner;
using TaxPlanner.Application.Features.Salary;
using TaxPlanner.Application.Features.Scenarios;
using TaxPlanner.Application.Features.Settings;
using TaxPlanner.Application.Features.Tax;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class UseCaseTests : IAsyncLifetime
{
    private const string Year = "2026-27";
    private TestHost _host = null!;

    public async Task InitializeAsync() => _host = await TestHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task RentalProperty_SurvivesBackupRestoreAndFeedsTaxCalculations()
    {
        var details = new TaxPlanner.Domain.Income.HousePropertyDetails(60_000m, 100_000m, 50m);
        var saved = await _host.SendAsync(new SaveOtherIncomeCommand(
            Year, OtherIncomeType.HouseProperty, new DateOnly(2027, 3, 31), 960_000m,
            4_000m, "Test property", HouseProperty: details));
        Assert.True(saved.IsSuccess);

        var backup = await _host.QueryAsync(new ExportBackupQuery(Year));
        await _host.SendAsync(new ResetTaxYearCommand(Year));
        var restored = await _host.SendAsync(new RestoreBackupCommand(backup.Json));
        Assert.True(restored.IsSuccess);

        var calculator = await _host.QueryAsync(new GetTaxCalculatorQuery(Year));
        Assert.Equal(details, Assert.Single(calculator.Workspace.OtherIncomeEntries!).HouseProperty);
        Assert.Equal(265_000m, calculator.Baseline.NewRegime.TaxableIncomeRaw);
        Assert.Equal(4_000m, calculator.Baseline.NewRegime.TdsPaid);
    }

    private Task<Result<SalarySummary>> SaveSyntheticSalaryAsync(string employer = "Synthetic Co") =>
        _host.SendAsync(new SaveSalaryProfileCommand(
            Year, 0, employer,
            Basic: 2_000_000m, Basket: 1_027_196m, Hra: 2_787_196m,
            EmployerPf: 240_000m, Gratuity: 145_608m, EmployerNps: 0m, EmployeePf: 0m,
            OtherCash: 0m, Superannuation: 0m, ProfessionalTaxAnnual: 2_500m,
            PfMode: PfCalculationMode.PercentOfBasic, PfRatePercent: 12m, GratuityRatePercent: 4.81m, MinWagePercent: 50m,
            AutoDeriveStatutoryComponents: false));

    [Fact]
    public async Task Planner_UsesProjectedSalaryTdsWithoutCountingItAsCreditedTds()
    {
        await SaveSyntheticSalaryAsync();
        await _host.SendAsync(new AddTaxPaymentCommand(
            Year, TaxPaymentType.Tds, new DateOnly(2026, 12, 31), 549_850m, "Payroll TDS"));
        await _host.SendAsync(new AddTaxPaymentCommand(
            Year, TaxPaymentType.ProjectedTds, new DateOnly(2027, 3, 31), 184_978.64m, "Projected payroll TDS"));

        var summary = await _host.QueryAsync(new GetPlannerQuery(Year));
        var advanceTax = summary.AdvanceTaxSummary!;

        Assert.Equal(549_850m, advanceTax.TotalTdsCredited);
        Assert.Equal(184_978.64m, advanceTax.ExpectedSalaryTds);
        Assert.Equal(
            Math.Max(0m, advanceTax.TotalTax - advanceTax.TotalTdsCredited - advanceTax.ExpectedSalaryTds),
            advanceTax.NetAdvanceTaxLiability);
    }

    private static WhatIfPreviewRequest WhatIf(decimal rent, string city, decimal sec123 = 150_000m, long? scenarioId = null) => new(
        Year, MonthlyRent: rent, City: city, Sec123: sec123, Sec124OwnNps: 0m, Sec126Self: 0m, Sec126Parents: 0m,
        ParentsSenior: false, Sec133: 0m, HomeLoanInterest: 0m, OtherTaxableIncome: 0m, TdsPaid: 0m, ScenarioId: scenarioId);

    private Task<WorkspaceSnapshot> WorkspaceAsync() =>
        _host.QueryAsync(new GetTaxCalculatorQuery(Year)).ContinueWith(t => t.Result.Workspace, TaskScheduler.Default);

    [Fact]
    public async Task SaveSalaryAndPreview_FlowsThroughApplicationPorts()
    {
        var summary = await SaveSyntheticSalaryAsync();
        Assert.Equal(6_200_000m, summary.Value.AnnualCtc);

        var preview = await _host.QueryAsync(new PreviewWhatIfQuery(WhatIf(100_000m, "Bengaluru")));

        Assert.Equal(1_489_280m, preview.NewRegime.TotalTaxRounded);
        Assert.Equal(1_243_910m, preview.OldRegime.TotalTaxRounded);
        Assert.Equal(TaxRegime.Old, preview.RecommendedRegime);
    }

    [Fact]
    public async Task BackupAndRestore_RoundTripPreservesDataAndRejectsTampering()
    {
        await SaveSyntheticSalaryAsync("RoundTrip Co");
        await _host.SendAsync(new AddRentPeriodCommand(Year, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), "Bengaluru", 65_000m, LandlordRelationship.Unrelated, true, ProofStatus.Verified));

        var backup = await _host.QueryAsync(new ExportBackupQuery(Year));
        Assert.Equal("taxplanner-backup-2026-27-20261230.json", backup.FileName);
        await _host.SendAsync(new ResetTaxYearCommand(Year));
        Assert.Empty((await WorkspaceAsync()).SalaryPeriods);

        Assert.True((await _host.SendAsync(new RestoreBackupCommand(backup.Json))).IsSuccess);
        var restored = await WorkspaceAsync();
        Assert.Equal("RoundTrip Co", Assert.Single(restored.SalaryPeriods).EmployerName);
        Assert.Equal(65_000m, Assert.Single(restored.RentPeriods).MonthlyRent);

        var tampered = await _host.SendAsync(new RestoreBackupCommand(backup.Json.Replace("RoundTrip Co", "Evil Co", StringComparison.Ordinal)));
        Assert.Equal("backup.integrity", tampered.Error?.Code);
    }

    [Fact]
    public async Task Restore_FailingMidway_RollsBackAndKeepsExistingData()
    {
        await SaveSyntheticSalaryAsync("Original Co");
        await _host.SendAsync(new AddTaxPaymentCommand(Year, TaxPaymentType.Tds, new DateOnly(2026, 6, 30), 10_000m, "ok"));

        // Validly hashed backup whose last row cannot be inserted (null tax_year violates NOT NULL).
        var ws = await WorkspaceAsync();
        var json = _host.Get<IBackupCodec>().Encode(new BackupContent(
            ws.Settings,
            [ws.SalaryPeriods[0] with { EmployerName = "Replaced Co" }],
            [], [],
            [ws.TaxPayments[0] with { TaxYear = null! }]), DateTimeOffset.UnixEpoch);

        await Assert.ThrowsAnyAsync<Exception>(() => _host.SendAsync(new RestoreBackupCommand(json)));

        var after = await WorkspaceAsync();
        Assert.Equal("Original Co", Assert.Single(after.SalaryPeriods).EmployerName);
        Assert.Single(after.TaxPayments);
    }

    [Fact]
    public async Task BackupExport_KeepsLegacyEnumCodesForCompatibility()
    {
        await _host.SendAsync(new AddTaxPaymentCommand(Year, TaxPaymentType.Tds, new DateOnly(2026, 6, 30), 1_000m, "x"));
        await _host.SendAsync(new AddRentPeriodCommand(Year, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), "Pune", 10_000m, LandlordRelationship.Parent, true, ProofStatus.ProofUploaded));

        var backup = (await _host.QueryAsync(new ExportBackupQuery(Year))).Json;

        Assert.Contains("\"Type\": \"TDS\"", backup, StringComparison.Ordinal);
        Assert.Contains("\"RegimePreference\": \"Auto\"", backup, StringComparison.Ordinal);
        Assert.Contains("\"LandlordRelationship\": \"Parent\"", backup, StringComparison.Ordinal);
        Assert.Contains("\"DocumentationStatus\": \"ProofUploaded\"", backup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TaxCalculatorInputs_PersistAcrossReloadsAndProtectSplitRent()
    {
        await SaveSyntheticSalaryAsync("Persist Co");
        var saved = await _host.SendAsync(new SaveTaxAssumptionsCommand(new WhatIfPreviewRequest(
            Year, MonthlyRent: 80_000m, City: "Pune",
            Sec123: 150_000m, Sec124OwnNps: 50_000m, Sec126Self: 25_000m, Sec126Parents: 50_000m,
            ParentsSenior: true, Sec133: 10_000m, HomeLoanInterest: 0m, OtherTaxableIncome: 12_000m, TdsPaid: 400_000m)));

        var ws = await WorkspaceAsync();
        var rent = Assert.Single(ws.RentPeriods);
        Assert.Equal((80_000m, "Pune"), (rent.MonthlyRent, rent.City));
        Assert.Equal(12_000m, ws.Settings.OtherTaxableIncome);
        Assert.Equal(400_000m, ws.TaxPayments.Where(p => p.Type == TaxPaymentType.Tds).Sum(p => p.Amount));
        Assert.Equal(saved.Value.OldRegime.TotalTaxRounded, (await _host.QueryAsync(new GetTaxCalculatorQuery(Year))).Baseline.OldRegime.TotalTaxRounded);

        // A split rent schedule from the HRA page must not be overwritten by the calculator's single rent field.
        await _host.SendAsync(new AddRentPeriodCommand(Year, new DateOnly(2026, 10, 1), new DateOnly(2027, 3, 31), "Bengaluru", 95_000m, LandlordRelationship.Unrelated, true, ProofStatus.Verified));
        await _host.SendAsync(new SaveTaxAssumptionsCommand(WhatIf(5_000m, "Other") with { Sec123 = 150_000m }));
        Assert.Equal(2, (await WorkspaceAsync()).RentPeriods.Count);
    }

    [Fact]
    public async Task Scenarios_SaveEvaluateAndExportCsv()
    {
        await SaveSyntheticSalaryAsync("Scen Co");
        await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, Year, "10% Appraisal", HikeBasis.BaseSalary, 10m, null,
            ComponentMode.Proportional, false, SalaryComponentCode.Basket, null, "", 0m, 0m, "")));

        var all = (await _host.QueryAsync(new GetScenariosQuery(Year))).Saved;
        Assert.Equal(6_820_000m, Assert.Single(all).Result.RevisedSummary.AnnualCtc);
        Assert.Equal("2026-12-30T12:00:00.0000000Z", all[0].Saved.CreatedAtUtc);

        var csv = await _host.QueryAsync(new ExportScenariosCsvQuery(Year));
        Assert.Contains("10% Appraisal", csv, StringComparison.Ordinal);
        Assert.Contains("6820000", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Planner_SuggestionsAttachmentsDuplicateRenameAndScenarioPreview()
    {
        await SaveSyntheticSalaryAsync("Phase3 Co");

        var scenarioId = (await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, Year, "Offer A", HikeBasis.Ctc, null, 7_000_000m,
            ComponentMode.Proportional, false, SalaryComponentCode.Basket, null, "", 0m, 0m, "")))).Value;
        var copyId = (await _host.SendAsync(new DuplicateScenarioCommand(scenarioId))).Value;
        await _host.SendAsync(new RenameScenarioCommand(copyId, "Offer B"));
        Assert.Contains((await _host.QueryAsync(new GetScenariosQuery(Year))).Saved, s => s.Saved.Name == "Offer B");

        var bytes = "synthetic-rent-receipt"u8.ToArray();
        var meta = (await _host.SendAsync(new UploadAttachmentCommand(Year, AttachmentCategory.HraForm124, 0, "receipt.txt", "text/plain", bytes))).Value;
        Assert.Equal(bytes, (await _host.QueryAsync(new GetAttachmentQuery(meta.Id)))!.Value.Bytes);
        await _host.SendAsync(new DeleteAttachmentCommand(meta.Id));
        Assert.Null(await _host.QueryAsync(new GetAttachmentQuery(meta.Id)));

        await _host.SendAsync(new SetSuggestionStatusCommand(Year, "sec124-employer-nps", RecommendationStatus.Reviewed));
        var planner = await _host.QueryAsync(new GetPlannerQuery(Year));
        Assert.Equal(12, planner.MonthlyCashflow.Count);
        Assert.Equal(4, planner.AdvanceTaxMilestones.Count);
        Assert.Contains(planner.Suggestions, x => x.Suggestion.RuleKey == "sec124-employer-nps" && x.Status == RecommendationStatus.Reviewed);

        var baselineCtc = (await _host.QueryAsync(new GetTaxCalculatorQuery(Year))).Baseline.SalarySummary.AnnualCtc;
        var scenarioPreview = await _host.QueryAsync(new PreviewWhatIfQuery(WhatIf(60_000m, "Bengaluru", scenarioId: copyId)));
        Assert.Equal(7_000_000m, scenarioPreview.SalarySummary.AnnualCtc);
        Assert.Equal(baselineCtc, (await _host.QueryAsync(new GetTaxCalculatorQuery(Year))).Baseline.SalarySummary.AnnualCtc);
    }

    [Fact]
    public async Task ResetTaxYear_RemovesAttachmentFilesFromDisk()
    {
        await _host.SendAsync(new UploadAttachmentCommand(Year, AttachmentCategory.General, 0, "receipt.txt", "text/plain", [1, 2, 3]));
        Assert.NotEmpty(Directory.GetFiles(_host.AttachmentsDirectory));

        await _host.SendAsync(new ResetTaxYearCommand(Year));

        Assert.Empty(Directory.GetFiles(_host.AttachmentsDirectory));
    }

    [Fact]
    public async Task UploadAttachment_WhenDatabaseInsertFails_LeavesNoFileBehind()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => _host.SendAsync(new UploadAttachmentCommand(null!, AttachmentCategory.General, 0, "receipt.txt", "text/plain", [1, 2, 3])));

        Assert.Empty(Directory.GetFiles(_host.AttachmentsDirectory));
    }

    [Fact]
    public async Task Commands_RejectInvalidInput()
    {
        Assert.Equal("payment.amount", (await _host.SendAsync(new AddTaxPaymentCommand(Year, TaxPaymentType.Tds, new DateOnly(2026, 6, 1), 0m, null))).Error?.Code);
        Assert.Equal("rent.dates", (await _host.SendAsync(new AddRentPeriodCommand(Year, new DateOnly(2026, 6, 1), new DateOnly(2026, 5, 1), "Pune", 1m, LandlordRelationship.Unrelated, false, ProofStatus.NotStarted))).Error?.Code);
        Assert.Equal("attachment.empty", (await _host.SendAsync(new UploadAttachmentCommand(Year, AttachmentCategory.General, 0, "x.txt", null, []))).Error?.Code);
        Assert.Equal("deduction.not_found", (await _host.SendAsync(new UpdateDeductionStatusCommand(999, ProofStatus.Verified, PlanningStatus.Paid))).Error?.Code);
        Assert.Equal("scenario.not_found", (await _host.SendAsync(new DuplicateScenarioCommand(999))).Error?.Code);
    }

    [Fact]
    public async Task DuplicateScenario_WorksOutsideTheDefaultTaxYear()
    {
        await _host.SendAsync(new SaveSalaryProfileCommand(
            "2027-28", 0, "Next Co", 2_000_000m, 1_000_000m, 1_000_000m, 240_000m, 140_000m, 0m, 0m, 0m, 0m, 2_500m,
            PfCalculationMode.PercentOfBasic, 12m, 4.81m, 50m, false));
        var id = (await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, "2027-28", "Next year", HikeBasis.BaseSalary, 8m, null,
            ComponentMode.Proportional, false, SalaryComponentCode.Basket, null, "", 0m, 0m, "")))).Value;

        var copyId = (await _host.SendAsync(new DuplicateScenarioCommand(id))).Value;

        Assert.Contains((await _host.QueryAsync(new GetScenariosQuery("2027-28"))).Saved, s => s.Saved.Id == copyId && s.Saved.Name == "Next year (Copy)");
    }

    [Fact]
    public async Task Settings_DefaultUntilSavedThenPersist()
    {
        var before = await _host.QueryAsync(new GetSettingsQuery(Year));
        Assert.False(before.Settings.IsGovernmentEmployer);

        await _host.SendAsync(new UpdateSettingsCommand(Year, true, true, 5_000m, 0m, 1_200m));

        var after = (await _host.QueryAsync(new GetSettingsQuery(Year))).Settings;
        Assert.True(after.IsGovernmentEmployer);
        Assert.Equal(5_000m, after.OtherTaxableIncome);
        Assert.Equal(before.Settings.ActiveRuleVersionId, after.ActiveRuleVersionId);
    }

    [Fact]
    public async Task SaveSalaryLedger_PersistsCustomCompanyLabelsAndRollsUpTotals()
    {
        var saved = await _host.SendAsync(new SaveSalaryLedgerCommand(
            Year, 0, "NextCorp India", 2_500m, PfCalculationMode.PercentOfBasic, 12m, 4.81m, 50m,
            AutoDeriveStatutoryComponents: false,
            Components:
            [
                new(SalaryComponentCode.Basic, "Base Pay", 1_800_000m),
                new(SalaryComponentCode.Hra, "HRA", 900_000m),
                new(SalaryComponentCode.Basket, "Special Allowance", 1_200_000m),
                new(SalaryComponentCode.OtherCash, "Variable Performance Bonus", 400_000m),
                new(SalaryComponentCode.OtherCash, "Broadband & Flexi Card", 100_000m),
                new(SalaryComponentCode.EmployerPf, "Employer EPF (Capped)", 21_600m),
                new(SalaryComponentCode.EmployeePf, "Employee EPF (Capped)", 21_600m),
            ]));

        Assert.True(saved.IsSuccess);
        var view = await _host.QueryAsync(new GetSalaryProfileQuery(Year));
        Assert.Equal(7, view.Components.Count);
        Assert.Contains(view.Components, c => c.Label == "Special Allowance" && c.AnnualAmount == 1_200_000m);
        Assert.Contains(view.Components, c => c.Label == "Variable Performance Bonus" && c.AnnualAmount == 400_000m);
        Assert.Equal(500_000m, view.CurrentPeriod!.OtherCash);
        Assert.Equal(21_600m, view.CurrentPeriod.EmployerPf);
        Assert.Equal(4_421_600m, view.Summary.AnnualCtc);
    }

    [Fact]
    public async Task Bonus_PersistsAndPropagatesAcrossTaxDashboardPlannerScenariosYoYAndCsv()
    {
        await SaveSyntheticSalaryAsync("Bonus Co");
        var zeroBonusTax = (await _host.QueryAsync(new GetTaxCalculatorQuery(Year))).Baseline.NewRegime.TotalTaxRounded;

        var saved = await _host.SendAsync(new SaveTaxAssumptionsCommand(WhatIf(0m, "Pune") with { BonusAmount = 500_000m }));
        Assert.True(saved.IsSuccess);
        Assert.Equal(500_000m, saved.Value.NewRegime.BonusIncome);
        Assert.Equal(500_000m, saved.Value.OldRegime.BonusIncome);
        Assert.True(saved.Value.NewRegime.TotalTaxRounded > zeroBonusTax);

        var ws = await WorkspaceAsync();
        Assert.Equal(500_000m, ws.Settings.BonusAmount);

        var dashboard = await _host.QueryAsync(new TaxPlanner.Application.Features.Dashboard.GetDashboardQuery(Year));
        Assert.Equal(500_000m, dashboard.Comparison.NewRegime.BonusIncome);
        Assert.Equal(saved.Value.NewRegime.TotalTaxRounded, dashboard.Comparison.NewRegime.TotalTaxRounded);

        var planner = await _host.QueryAsync(new GetPlannerQuery(Year));
        Assert.Equal(saved.Value.NewRegime.TotalTaxRounded, planner.Comparison.NewRegime.TotalTaxRounded);
        Assert.Equal(planner.Comparison.NewRegime.TotalTaxRounded, planner.AdvanceTaxMilestones[^1].CumulativeTarget);

        var yoy = await _host.QueryAsync(new TaxPlanner.Application.Features.YoY.SimulateYoYQuery(Year, 2, 10m));
        Assert.Equal(saved.Value.NewRegime.TotalTaxRounded, yoy[0].NewTax);

        var csv = await _host.QueryAsync(new ExportTaxComparisonCsvQuery(Year));
        Assert.Contains("Bonus / Variable Pay,500000,500000", csv, StringComparison.Ordinal);

        // Scenario with its own joining bonus overrides baseline bonus when BonusAmount is omitted,
        // and respects an explicit BonusAmount=0 override on /Tax without altering saved baseline.
        var scenarioId = (await _host.SendAsync(new SaveScenarioCommand(new PersistedScenario(
            0, Year, "Offer With Bonus", HikeBasis.Ctc, null, 6_200_000m,
            ComponentMode.Proportional, false, SalaryComponentCode.Basket, null, "Joining bonus", 200_000m, 0m, "")))).Value;

        var defaultScenarioPreview = await _host.QueryAsync(new PreviewWhatIfQuery(WhatIf(0m, "Pune", scenarioId: scenarioId)));
        Assert.Equal(200_000m, defaultScenarioPreview.NewRegime.BonusIncome);

        var zeroOverridePreview = await _host.QueryAsync(new PreviewWhatIfQuery(WhatIf(0m, "Pune", scenarioId: scenarioId) with { BonusAmount = 0m }));
        Assert.Equal(0m, zeroOverridePreview.NewRegime.BonusIncome);
        Assert.Equal(500_000m, (await WorkspaceAsync()).Settings.BonusAmount);

        var bonusSplit = await _host.QueryAsync(new GetBonusBreakdownQuery(WhatIf(0m, "Pune") with { BonusAmount = 500_000m }));
        Assert.NotNull(bonusSplit);
        Assert.Equal(500_000m, bonusSplit.BonusAmount);
        Assert.Equal(zeroBonusTax, bonusSplit.NewBaseTax);
        Assert.Equal(saved.Value.NewRegime.TotalTaxRounded, bonusSplit.NewBaseTax + bonusSplit.NewBonusTax);
        Assert.Equal(saved.Value.OldRegime.TotalTaxRounded, bonusSplit.OldBaseTax + bonusSplit.OldBonusTax);
        Assert.True(bonusSplit.NewBonusTax > 0m);
        Assert.True(bonusSplit.OldBonusTax > 0m);
    }
}