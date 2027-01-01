using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Web.Pages;

public sealed class IncomeModel(ITaxYearContext taxYearContext) : PageModel
{
    public IncomeView View { get; private set; } = null!;
    public SalaryVsConsultingComparison? OfferComparison { get; private set; }

    public Task<IActionResult> OnGetAsync(
        decimal? offerCtc, decimal? contractAmount, decimal? healthInsurance,
        CancellationToken cancellationToken) =>
        Task.FromResult<IActionResult>(RedirectToPage("/Consulting", new { offerCtc, contractAmount, healthInsurance }));

    public async Task<IActionResult> OnPostImportCapitalGainsCsvAsync(
        IFormFile? csvFile,
        [FromServices] ICommandHandler<ImportCapitalGainsCsvCommand, Result<CapitalGainsCsvImportResult>> import,
        CancellationToken cancellationToken)
    {
        if (csvFile is null || csvFile.Length == 0)
        {
            TempData["ErrorMessage"] = "Select a CSV file to import.";
            return RedirectToPage();
        }
        using var reader = new StreamReader(csvFile.OpenReadStream());
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var res = await import.HandleAsync(new ImportCapitalGainsCsvCommand(taxYear, await reader.ReadToEndAsync(cancellationToken)), cancellationToken);
        if (res.IsSuccess)
        {
            var r = res.Value;
            TempData["StatusMessage"] = $"Imported {r.Imported.Count} lot(s); skipped {r.DuplicateCount} duplicate(s)" + (r.Errors.Count > 0 ? $"; {r.Errors.Count} error(s)." : ".");
        }
        else
            TempData["ErrorMessage"] = res.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddReceiptAsync(
        string clientName, DateOnly invoiceDate, DateOnly? receivedDate,
        decimal amountBeforeGst, decimal gstAmount, decimal tdsDeducted,
        ReceiptMode receiptMode, GstSupplyType supplyType, string? note,
        [FromServices] ICommandHandler<SaveConsultingReceiptCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveConsultingReceiptCommand(
            taxYear, clientName, invoiceDate, receivedDate, amountBeforeGst, gstAmount,
            tdsDeducted, receiptMode, supplyType, note), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Invoice added." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteReceiptAsync(long id, [FromServices] ICommandHandler<DeleteConsultingReceiptCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteConsultingReceiptCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Invoice removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddExpenseAsync(
        string category, DateOnly expenseDate, decimal amount, bool isDepreciation, string? note,
        [FromServices] ICommandHandler<SaveConsultingExpenseCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveConsultingExpenseCommand(
            taxYear, category, expenseDate, amount, isDepreciation, note), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Expense added." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteExpenseAsync(long id, [FromServices] ICommandHandler<DeleteConsultingExpenseCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteConsultingExpenseCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Expense removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSaveSettingsAsync(
        ConsultingMethod method, decimal? declaredProfitOverride,
        bool isGstRegistered, bool isQrmpFiler, bool isSpecialCategoryState,
        bool hasOptedOutToOldRegime, bool hasUsedOneTimeSwitchBack,
        [FromServices] ICommandHandler<UpdateConsultingSettingsCommand, Result> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        await save.HandleAsync(new UpdateConsultingSettingsCommand(
            taxYear, method, declaredProfitOverride, isGstRegistered, isQrmpFiler,
            isSpecialCategoryState, hasOptedOutToOldRegime, hasUsedOneTimeSwitchBack), cancellationToken);
        TempData["StatusMessage"] = "Consulting & GST settings updated.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddCapitalGainAsync(
        AssetCategory assetCategory, string securityName, DateOnly buyDate, DateOnly? sellDate,
        decimal buyCost, decimal saleValue, decimal? fairMarketValue2018, decimal transferExpenses,
        decimal units, string? note,
        [FromServices] ICommandHandler<SaveCapitalGainLotCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveCapitalGainLotCommand(
            taxYear, assetCategory, securityName, buyDate, sellDate, buyCost, saleValue,
            fairMarketValue2018, transferExpenses, units, note), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Capital gain lot saved." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteCapitalGainAsync(long id, [FromServices] ICommandHandler<DeleteCapitalGainLotCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteCapitalGainLotCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Capital gain lot removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddOtherIncomeAsync(
        OtherIncomeType type, DateOnly date, decimal amount, decimal tdsDeducted, string? description,
        [FromServices] ICommandHandler<SaveOtherIncomeCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveOtherIncomeCommand(
            taxYear, type, date, amount, tdsDeducted, description), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? "Other income entry saved." : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteOtherIncomeAsync(long id, [FromServices] ICommandHandler<DeleteOtherIncomeCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteOtherIncomeCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Other income entry removed.";
        return RedirectToPage();
    }
}
