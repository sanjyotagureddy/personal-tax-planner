using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;

namespace TaxPlanner.Web.Pages;

public sealed class ConsultingModel(ITaxYearContext taxYearContext, IQueryHandler<GetIncomeQuery, IncomeView> getIncome) : PageModel
{
    public IncomeView View { get; private set; } = null!;
    public SalaryVsConsultingComparison? OfferComparison { get; private set; }

    public async Task OnGetAsync(decimal? offerCtc, decimal? contractAmount, decimal? healthInsurance, CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        View = await getIncome.HandleAsync(new GetIncomeQuery(taxYear), cancellationToken);
        if (offerCtc is > 0m && contractAmount is > 0m)
        {
            OfferComparison = OptimisationEngine.CompareSalaryVsConsulting(
                taxYear, offerCtc.Value, contractAmount.Value, healthInsurance ?? 0m, View.Rule);
        }
    }

    public async Task<IActionResult> OnPostAddReceiptAsync(
        string clientName, DateOnly invoiceDate, DateOnly? receivedDate,
        decimal amountBeforeGst, decimal gstAmount, decimal tdsDeducted,
        ReceiptMode receiptMode, GstSupplyType supplyType, string? note, long id,
        [FromServices] ICommandHandler<SaveConsultingReceiptCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveConsultingReceiptCommand(
            taxYear, clientName, invoiceDate, receivedDate, amountBeforeGst, gstAmount,
            tdsDeducted, receiptMode, supplyType, note, Id: id), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? (id > 0 ? "Invoice updated — recalculated automatically in Tax Calculator." : "Invoice added — included automatically in Tax Calculator.")
            : result.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteReceiptAsync(long id, [FromServices] ICommandHandler<DeleteConsultingReceiptCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteConsultingReceiptCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Invoice removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddExpenseAsync(
        string category, DateOnly expenseDate, decimal amount, bool isDepreciation, string? note, long id,
        [FromServices] ICommandHandler<SaveConsultingExpenseCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveConsultingExpenseCommand(
            taxYear, category, expenseDate, amount, isDepreciation, note, Id: id), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? (id > 0 ? "Expense updated." : "Expense added.") : result.Error!.Message;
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
        TempData["StatusMessage"] = "Consulting settings saved (cross-year GST & Form 10-IEA flags live in Profile).";
        return RedirectToPage();
    }
}
