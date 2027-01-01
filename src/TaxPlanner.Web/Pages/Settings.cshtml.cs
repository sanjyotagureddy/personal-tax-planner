using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Backup;
using TaxPlanner.Application.Features.Settings;
using TaxPlanner.Domain;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class SettingsModel(ITaxYearContext taxYearContext, IQueryHandler<GetSettingsQuery, SettingsView> getSettings) : PageModel
{
    private static readonly System.Text.Json.JsonSerializerOptions RuleExportJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
    [BindProperty] public bool IsGovernmentEmployer { get; set; }
    [BindProperty] public bool AutoIncludeEmployeePfInSec123 { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Bonus amount cannot be negative.")]
    public decimal BonusAmount { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Other taxable income cannot be negative.")]
    public decimal OtherTaxableIncome { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Excess employer accretion cannot be negative.")]
    public decimal EmployerExcessAccretion { get; set; }

    [BindProperty, Range(0, double.MaxValue, ErrorMessage = "Other payroll deductions cannot be negative.")]
    public decimal OtherPayrollDeductionsAnnual { get; set; }

    [BindProperty] public IFormFile? BackupFile { get; set; }

    public string TaxYear { get; private set; } = string.Empty;
    public TaxRuleProfile ActiveRule { get; private set; } = null!;
    public List<PersistedSnapshot> Snapshots { get; private set; } = [];
    public string DatabasePath { get; private set; } = string.Empty;
    public IReadOnlyList<string> AvailableTaxYears { get; private set; } = [];
    public string SuggestedNextTaxYear { get; private set; } = string.Empty;
    public BackupVerificationSummary? PendingBackup { get; private set; }
    public string? PendingBackupToken { get; private set; }

    public async Task OnGetAsync(string? restoreToken, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        if (Guid.TryParseExact(restoreToken, "N", out var guid)
            && TempData["PendingBackupJson"] is string summaryJson
            && System.IO.File.Exists(PendingBackupPath(guid.ToString("N"))))
        {
            PendingBackupToken = guid.ToString("N");
            PendingBackup = System.Text.Json.JsonSerializer.Deserialize<BackupVerificationSummary>(summaryJson);
        }
    }

    public async Task<IActionResult> OnPostSetActiveTaxYearAsync(
        string taxYear,
        string? returnUrl,
        [FromServices] ICommandHandler<SetActiveTaxYearCommand, Result> setTaxYear,
        CancellationToken cancellationToken)
    {
        var result = await setTaxYear.HandleAsync(new SetActiveTaxYearCommand(taxYear), cancellationToken);
        if (result.IsSuccess)
            TempData["StatusMessage"] = $"Switched active tax year to TY {taxYear}.";
        else
            TempData["ErrorMessage"] = result.Error!.Message;

        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToPage("/Index");
    }

    public async Task<IActionResult> OnPostCreateTaxYearAsync(
        string newTaxYear,
        string sourceTaxYear,
        bool switchToNewYear,
        bool copyLatestSalaryFullYear,
        bool copyDeductions,
        [FromServices] ICommandHandler<CreateTaxYearCommand, Result<string>> createTaxYear,
        CancellationToken cancellationToken)
    {
        var result = await createTaxYear.HandleAsync(
            new CreateTaxYearCommand(newTaxYear, sourceTaxYear, switchToNewYear, copyLatestSalaryFullYear, copyDeductions),
            cancellationToken);
        if (result.IsSuccess)
            TempData["StatusMessage"] = $"Created Draft rule file rules/ty-{result.Value}.json (cloned from TY {sourceTaxYear}) — ready to use immediately.";
        else
            TempData["ErrorMessage"] = result.Error!.Message;

        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetDownloadRuleJsonAsync(CancellationToken cancellationToken)
    {
        TaxYear = await CurrentTaxYearAsync(cancellationToken);
        var view = await getSettings.HandleAsync(new GetSettingsQuery(TaxYear), cancellationToken);
        var json = System.Text.Json.JsonSerializer.Serialize(view.ActiveRule, RuleExportJsonOptions);
        return File(Encoding.UTF8.GetBytes(json), "application/json", $"ty-{TaxYear}.json");
    }

    public async Task<IActionResult> OnPostSaveSettingsAsync([FromServices] ICommandHandler<UpdateSettingsCommand, Result> updateSettings, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            ViewData["ErrorMessage"] = ModelState.FirstErrorMessage();
            await LoadAsync(cancellationToken);
            return Page();
        }

        await updateSettings.HandleAsync(new UpdateSettingsCommand(
            await CurrentTaxYearAsync(cancellationToken), IsGovernmentEmployer, AutoIncludeEmployeePfInSec123,
            OtherTaxableIncome, EmployerExcessAccretion, OtherPayrollDeductionsAnnual, BonusAmount), cancellationToken);
        TempData["StatusMessage"] = "Tax year settings saved.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportBackupAsync(string? passphrase, [FromServices] IQueryHandler<ExportBackupQuery, BackupFile> exportBackup, CancellationToken cancellationToken)
    {
        var backup = await exportBackup.HandleAsync(new ExportBackupQuery(await CurrentTaxYearAsync(cancellationToken), passphrase), cancellationToken);
        return File(Encoding.UTF8.GetBytes(backup.Json), "application/json", backup.FileName);
    }

    public async Task<IActionResult> OnPostVerifyBackupAsync(
        string? restorePassphrase,
        [FromServices] IQueryHandler<VerifyBackupQuery, Result<VerifiedBackupResult>> verifyBackup,
        CancellationToken cancellationToken)
    {
        if (BackupFile is null || BackupFile.Length == 0)
        {
            TempData["ErrorMessage"] = "Please select a valid JSON backup file.";
            return RedirectToPage();
        }

        using var reader = new StreamReader(BackupFile.OpenReadStream());
        var result = await verifyBackup.HandleAsync(new VerifyBackupQuery(await reader.ReadToEndAsync(cancellationToken), restorePassphrase), cancellationToken);
        if (result.IsFailure)
        {
            TempData["ErrorMessage"] = $"Verification failed: {result.Error!.Message}";
            return RedirectToPage();
        }

        var token = Guid.NewGuid().ToString("N");
        await System.IO.File.WriteAllTextAsync(PendingBackupPath(token), result.Value.NormalizedPlainEnvelopeJson, cancellationToken);
        TempData["PendingBackupJson"] = System.Text.Json.JsonSerializer.Serialize(result.Value.Summary);
        return RedirectToPage(new { restoreToken = token });
    }

    public async Task<IActionResult> OnPostConfirmRestoreAsync(
        string restoreToken,
        [FromServices] ICommandHandler<RestoreBackupCommand, Result> restoreBackup,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(restoreToken, "N", out var guid))
        {
            TempData["ErrorMessage"] = "Restore session expired. Please verify the backup file again.";
            return RedirectToPage();
        }

        var path = PendingBackupPath(guid.ToString("N"));
        if (!System.IO.File.Exists(path))
        {
            TempData["ErrorMessage"] = "Verified backup payload not found. Please verify the file again.";
            return RedirectToPage();
        }

        var json = await System.IO.File.ReadAllTextAsync(path, cancellationToken);
        System.IO.File.Delete(path);

        var result = await restoreBackup.HandleAsync(new RestoreBackupCommand(json), cancellationToken);
        if (result.IsSuccess)
            TempData["StatusMessage"] = "Backup verified and restored successfully (including attachments).";
        else
            TempData["ErrorMessage"] = $"Restore failed: {result.Error!.Message}";

        return RedirectToPage();
    }

    public IActionResult OnPostCancelRestore(string restoreToken)
    {
        if (Guid.TryParseExact(restoreToken, "N", out var guid))
        {
            var path = PendingBackupPath(guid.ToString("N"));
            if (System.IO.File.Exists(path))
                System.IO.File.Delete(path);
        }
        TempData["StatusMessage"] = "Backup restore cancelled — no data was changed.";
        return RedirectToPage();
    }

    private static string PendingBackupPath(string tokenN) =>
        Path.Combine(Path.GetTempPath(), $"taxplanner-restore-{tokenN}.json");

    public async Task<IActionResult> OnPostResetYearAsync([FromServices] ICommandHandler<ResetTaxYearCommand, Result> resetTaxYear, CancellationToken cancellationToken)
    {
        var taxYear = await CurrentTaxYearAsync(cancellationToken);
        await resetTaxYear.HandleAsync(new ResetTaxYearCommand(taxYear), cancellationToken);
        TempData["StatusMessage"] = $"All TY {taxYear} records cleared from local SQLite database.";
        return RedirectToPage();
    }

    private async Task<string> CurrentTaxYearAsync(CancellationToken cancellationToken) =>
        (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        TaxYear = await CurrentTaxYearAsync(cancellationToken);
        var view = await getSettings.HandleAsync(new GetSettingsQuery(TaxYear), cancellationToken);
        IsGovernmentEmployer = view.Settings.IsGovernmentEmployer;
        AutoIncludeEmployeePfInSec123 = view.Settings.AutoIncludeEmployeePfInSec123;
        BonusAmount = view.Settings.BonusAmount;
        OtherTaxableIncome = view.Settings.OtherTaxableIncome;
        EmployerExcessAccretion = view.Settings.EmployerExcessAccretion;
        OtherPayrollDeductionsAnnual = view.Settings.OtherPayrollDeductionsAnnual;
        ActiveRule = view.ActiveRule;
        Snapshots = view.Snapshots;
        DatabasePath = view.DatabasePath;
        AvailableTaxYears = view.AvailableTaxYears;
        if (view.AvailableTaxYears.Count > 0 && TaxPlanner.Domain.Common.TaxYear.TryParse(view.AvailableTaxYears[0], out var latestTy))
            SuggestedNextTaxYear = latestTy.AddYears(1).ToString();
    }
}
