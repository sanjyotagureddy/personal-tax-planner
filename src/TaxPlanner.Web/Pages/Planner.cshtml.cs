using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Planner;
using TaxPlanner.Domain;
using TaxPlanner.Web.Infrastructure;
using TaxPlanner.Web.Services;

namespace TaxPlanner.Web.Pages;

public sealed class DeductionFormInput
{
    public long Id { get; set; }
    public DeductionCategory Category { get; set; } = DeductionCategory.Sec123;

    [Range(0, double.MaxValue, ErrorMessage = "Amount paid cannot be negative.")]
    public decimal AmountPaid { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Eligible amount cannot be negative.")]
    public decimal EligibleAmount { get; set; }

    public bool IsSenior { get; set; }
    public PlanningStatus PlanningStatus { get; set; } = PlanningStatus.Planned;
    public ProofStatus ProofStatus { get; set; } = ProofStatus.NotStarted;

    [StringLength(200)]
    public string Note { get; set; } = string.Empty;
}

public sealed class PaymentFormInput
{
    public long Id { get; set; }
    public long? EmployerPeriodId { get; set; }
    public TaxPaymentType Type { get; set; } = TaxPaymentType.Tds;
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(0, double.MaxValue, ErrorMessage = "Payment amount cannot be negative.")]
    public decimal Amount { get; set; }

    [StringLength(200)]
    public string Notes { get; set; } = string.Empty;
}

public sealed class PreviousEmployerFormInput
{
    public long Id { get; set; }
    [Required(ErrorMessage = "Previous employer name is required."), StringLength(120)]
    public string EmployerName { get; set; } = string.Empty;

    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Basic salary cannot be negative.")]
    public decimal Basic { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Basket of allowances cannot be negative.")]
    public decimal Basket { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "HRA cannot be negative.")]
    public decimal Hra { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Professional tax cannot be negative.")]
    public decimal PtAnnual { get; set; }
}

public sealed class AttachmentFormInput
{
    public AttachmentCategory OwnerType { get; set; } = AttachmentCategory.General;
    public long OwnerId { get; set; }
    public IFormFile? ProofFile { get; set; }
}

public sealed class PlannerModel(ITaxYearContext taxYearContext, IQueryHandler<GetPlannerQuery, PlannerSummary> getPlanner) : PageModel
{
    [BindProperty] public DeductionFormInput Deduction { get; set; } = new();
    [BindProperty] public PaymentFormInput Payment { get; set; } = new();
    [BindProperty] public PreviousEmployerFormInput PreviousEmployer { get; set; } = new();
    [BindProperty] public AttachmentFormInput Attachment { get; set; } = new();

    public string TaxYear { get; private set; } = string.Empty;
    public PlannerSummary Summary { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var taxYear = await taxYearContext.GetCurrentAsync(cancellationToken);
        PreviousEmployer.StartDate = taxYear.StartDate;
        PreviousEmployer.EndDate = taxYear.StartDate.AddMonths(3).AddDays(-1);
        await LoadAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAddDeductionAsync([FromServices] ICommandHandler<AddDeductionCommand, Result> add, CancellationToken cancellationToken)
    {
        if (!ModelState.IsPrefixValid(nameof(Deduction)))
            return await FailValidationAsync(ModelState.FirstErrorForPrefix(nameof(Deduction)), cancellationToken);

        var result = await add.HandleAsync(new AddDeductionCommand(
            await TaxYearAsync(cancellationToken), Deduction.Category, Deduction.AmountPaid, Deduction.EligibleAmount,
            Deduction.IsSenior, Deduction.PlanningStatus, Deduction.ProofStatus, Deduction.Note, Id: Deduction.Id), cancellationToken);
        return RedirectWithResult(result, Deduction.Id > 0 ? "Deduction entry updated." : "Deduction entry added.");
    }

    public async Task<IActionResult> OnPostUpdateProofStatusAsync(long id, ProofStatus proofStatus, PlanningStatus planningStatus,
        [FromServices] ICommandHandler<UpdateDeductionStatusCommand, Result> update, CancellationToken cancellationToken) =>
        RedirectWithResult(await update.HandleAsync(new UpdateDeductionStatusCommand(id, proofStatus, planningStatus), cancellationToken), "Deduction status updated.");

    public async Task<IActionResult> OnPostDeleteDeductionAsync(long id, [FromServices] ICommandHandler<DeleteDeductionCommand, Result> delete, CancellationToken cancellationToken) =>
        RedirectWithResult(await delete.HandleAsync(new DeleteDeductionCommand(id), cancellationToken), "Deduction entry removed.");

    public async Task<IActionResult> OnPostUploadAttachmentAsync([FromServices] ICommandHandler<UploadAttachmentCommand, Result<PersistedAttachment>> upload, CancellationToken cancellationToken)
    {
        if (Attachment.ProofFile is null || Attachment.ProofFile.Length == 0)
            return RedirectWithResult(Error.Validation("attachment.empty", "Select a file to upload."), string.Empty);
        if (Attachment.ProofFile.Length > UploadAttachmentCommand.MaxBytes)
            return RedirectWithResult(Error.Validation("attachment.too_large", "Attachment exceeds the 10 MB local limit."), string.Empty);

        using var buffer = new MemoryStream();
        await Attachment.ProofFile.CopyToAsync(buffer, cancellationToken);
        var result = await upload.HandleAsync(new UploadAttachmentCommand(
            await TaxYearAsync(cancellationToken), Attachment.OwnerType, Attachment.OwnerId, Attachment.ProofFile.FileName, Attachment.ProofFile.ContentType, buffer.ToArray()), cancellationToken);
        return RedirectWithResult(result, $"Stored private proof '{Path.GetFileName(Attachment.ProofFile.FileName)}' with SHA-256 hash.");
    }

    public async Task<IActionResult> OnGetDownloadAttachmentAsync(long id, [FromServices] IQueryHandler<GetAttachmentQuery, (PersistedAttachment Meta, byte[] Bytes)?> get, CancellationToken cancellationToken)
    {
        var item = await get.HandleAsync(new GetAttachmentQuery(id), cancellationToken);
        return item is { } found ? File(found.Bytes, found.Meta.ContentType, found.Meta.OriginalFileName) : NotFound();
    }

    public async Task<IActionResult> OnPostDeleteAttachmentAsync(long id, [FromServices] ICommandHandler<DeleteAttachmentCommand, Result> delete, CancellationToken cancellationToken) =>
        RedirectWithResult(await delete.HandleAsync(new DeleteAttachmentCommand(id), cancellationToken), "Attachment deleted from local storage.");

    public async Task<IActionResult> OnPostSuggestionStatusAsync(string ruleKey, RecommendationStatus status,
        [FromServices] ICommandHandler<SetSuggestionStatusCommand, Result> setStatus, CancellationToken cancellationToken) =>
        RedirectWithResult(
            await setStatus.HandleAsync(new SetSuggestionStatusCommand(await TaxYearAsync(cancellationToken), ruleKey, status), cancellationToken),
            $"Marked suggestion '{ruleKey}' as {status.Label()}.");

    public async Task<IActionResult> OnPostAddPaymentAsync([FromServices] ICommandHandler<AddTaxPaymentCommand, Result> add, CancellationToken cancellationToken)
    {
        if (!ModelState.IsPrefixValid(nameof(Payment)))
            return await FailValidationAsync(ModelState.FirstErrorForPrefix(nameof(Payment)), cancellationToken);

        return RedirectWithResult(
            await add.HandleAsync(new AddTaxPaymentCommand(await TaxYearAsync(cancellationToken), Payment.Type, Payment.Date, Payment.Amount, Payment.Notes, Id: Payment.Id, EmployerPeriodId: Payment.EmployerPeriodId), cancellationToken),
            Payment.Id > 0
                ? $"Updated {Payment.Type.Label()} payment to {FormatInr.Currency(Payment.Amount)}."
                : $"Recorded {Payment.Type.Label()} payment of {FormatInr.Currency(Payment.Amount)}.");
    }

    public async Task<IActionResult> OnPostDeletePaymentAsync(long id, [FromServices] ICommandHandler<DeleteTaxPaymentCommand, Result> delete, CancellationToken cancellationToken) =>
        RedirectWithResult(await delete.HandleAsync(new DeleteTaxPaymentCommand(id), cancellationToken), "Tax payment removed.");

    public async Task<IActionResult> OnPostAddPreviousEmployerAsync([FromServices] ICommandHandler<AddPreviousEmployerCommand, Result> add, CancellationToken cancellationToken)
    {
        if (!ModelState.IsPrefixValid(nameof(PreviousEmployer)))
            return await FailValidationAsync(ModelState.FirstErrorForPrefix(nameof(PreviousEmployer)), cancellationToken);

        return RedirectWithResult(
            await add.HandleAsync(new AddPreviousEmployerCommand(
                await TaxYearAsync(cancellationToken), PreviousEmployer.EmployerName, PreviousEmployer.StartDate,
                PreviousEmployer.EndDate, PreviousEmployer.Basic, PreviousEmployer.Basket, PreviousEmployer.Hra, PreviousEmployer.PtAnnual, Id: PreviousEmployer.Id), cancellationToken),
            PreviousEmployer.Id > 0
                ? $"Updated employer period '{PreviousEmployer.EmployerName.Trim()}'."
                : $"Added previous employer period '{PreviousEmployer.EmployerName.Trim()}'.");
    }

    public async Task<IActionResult> OnPostDeleteEmployerPeriodAsync(long id, [FromServices] ICommandHandler<DeleteSalaryPeriodCommand, Result> delete, CancellationToken cancellationToken) =>
        RedirectWithResult(await delete.HandleAsync(new DeleteSalaryPeriodCommand(id), cancellationToken), "Employer period removed.");

    private RedirectToPageResult RedirectWithResult(Result result, string successMessage)
    {
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? successMessage : result.Error!.Message;
        return RedirectToPage();
    }

    private async Task<IActionResult> FailValidationAsync(string message, CancellationToken cancellationToken)
    {
        ViewData["ErrorMessage"] = message;
        await LoadAsync(cancellationToken);
        return Page();
    }

    private async Task<string> TaxYearAsync(CancellationToken cancellationToken) =>
        (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        TaxYear = await TaxYearAsync(cancellationToken);
        Summary = await getPlanner.HandleAsync(new GetPlannerQuery(TaxYear), cancellationToken);
    }
}
