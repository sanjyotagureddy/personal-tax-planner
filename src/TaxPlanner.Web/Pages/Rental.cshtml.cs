using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Web.Pages;

public sealed class RentalInput
{
    public long Id { get; set; }
    [Required, StringLength(200)] public string Description { get; set; } = "";
    public DateOnly Date { get; set; }
    [Range(0, double.MaxValue)] public decimal GrossAnnualValue { get; set; }
    [Range(0, double.MaxValue)] public decimal MunicipalTaxesPaid { get; set; }
    [Range(0, double.MaxValue)] public decimal LoanInterest { get; set; }
    [Range(0.01, 100)] public decimal OwnershipPercent { get; set; } = 100m;
    [Range(0, double.MaxValue)] public decimal TdsDeducted { get; set; }
}

public sealed class RentalModel(ITaxYearContext yearContext, IOtherIncomeRepository income) : PageModel
{
    [BindProperty] public RentalInput Input { get; set; } = new();
    public string TaxYear { get; private set; } = "";
    public List<PersistedOtherIncome> Properties { get; private set; } = [];

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        TaxYear = (await yearContext.GetCurrentAsync(cancellationToken)).ToString();
        Properties = (await income.ListAsync(TaxYear, cancellationToken))
            .Where(p => p.Type == OtherIncomeType.HouseProperty).ToList();
    }

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        Input.Date = Domain.Common.TaxYear.Parse(TaxYear).EndDate;
        if (id is not null)
        {
            var row = Properties.Find(p => p.Id == id);
            if (row is null) return NotFound();
            var details = row.HouseProperty ?? throw new InvalidOperationException("Missing property details.");
            Input = new RentalInput
            {
                Id = row.Id, Description = row.Description, Date = row.Date, GrossAnnualValue = row.Amount,
                MunicipalTaxesPaid = details.MunicipalTaxesPaid, LoanInterest = details.LoanInterest,
                OwnershipPercent = details.OwnershipPercent, TdsDeducted = row.TdsDeducted,
            };
        }
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(
        [FromServices] ICommandHandler<SaveOtherIncomeCommand, Result<long>> save, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        if (!ModelState.IsValid) return Page();
        if (!Domain.Common.TaxYear.Parse(TaxYear).Contains(Input.Date))
        {
            ModelState.AddModelError("Input.Date", "The date must be within the active tax year.");
            return Page();
        }
        if (Input.Id > 0 && !Properties.Any(p => p.Id == Input.Id)) return NotFound();
        var result = await save.HandleAsync(new SaveOtherIncomeCommand(
            TaxYear, OtherIncomeType.HouseProperty, Input.Date, Input.GrossAnnualValue, Input.TdsDeducted,
            Input.Description, Input.Id, new HousePropertyDetails(
                Input.MunicipalTaxesPaid, Input.LoanInterest, Input.OwnershipPercent)), cancellationToken);
        if (result.IsFailure)
        {
            ModelState.AddModelError("", result.Error!.Message);
            return Page();
        }
        TempData["StatusMessage"] = "Rental property saved and included in tax calculations.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        if (!Properties.Any(p => p.Id == id)) return NotFound();
        await income.DeleteAsync(id, cancellationToken);
        TempData["StatusMessage"] = "Rental property removed.";
        return RedirectToPage();
    }
}
