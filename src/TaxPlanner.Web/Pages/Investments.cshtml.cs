using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Income;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Web.Pages;

public sealed class InvestmentsModel(ITaxYearContext taxYearContext, IQueryHandler<GetIncomeQuery, IncomeView> getIncome) : PageModel
{
    public IncomeView View { get; private set; } = null!;
    public CapitalGainsSummary? GainsSummary { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        View = await getIncome.HandleAsync(new GetIncomeQuery(taxYear), cancellationToken);
        if (View.CapitalGainLots.Count > 0)
            GainsSummary = CapitalGainsCalculator.Calculate([.. View.CapitalGainLots.Select(l => l.ToEngineModel())], 0m, 0m, View.Rule);
    }

    public async Task<IActionResult> OnPostAddCapitalGainAsync(
        AssetCategory assetCategory, string securityName, DateOnly buyDate, DateOnly? sellDate,
        decimal buyCost, decimal saleValue, decimal? fairMarketValue2018, decimal transferExpenses,
        decimal units, string? note, long id,
        [FromServices] ICommandHandler<SaveCapitalGainLotCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveCapitalGainLotCommand(
            taxYear, assetCategory, securityName, buyDate, sellDate, buyCost, saleValue,
            fairMarketValue2018, transferExpenses, units, note, Id: id), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? (id > 0 ? "Capital gain lot updated — recalculated automatically in Tax Calculator." : "Capital gain lot saved — included automatically in Tax Calculator.")
            : result.Error!.Message;
        return RedirectToPage(null, null, null, "capital-gains");
    }

    public async Task<IActionResult> OnPostDeleteCapitalGainAsync(long id, [FromServices] ICommandHandler<DeleteCapitalGainLotCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteCapitalGainLotCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Capital gain lot removed.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostImportCapitalGainsCsvAsync(
        IFormFile? csvFile,
        [FromServices] ICommandHandler<ImportCapitalGainsCsvCommand, Result<CapitalGainsCsvImportResult>> importCsv,
        [FromServices] ICommandHandler<ImportBrokerXlsxCommand, Result<BrokerImportResult>> importXlsx,
        CancellationToken cancellationToken)
    {
        if (csvFile is null || csvFile.Length == 0)
        {
            TempData["ErrorMessage"] = "Select a CSV or XLSX statement file to import.";
            return RedirectToPage();
        }
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        if (Path.GetExtension(csvFile.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = csvFile.OpenReadStream();
            var res = await importXlsx.HandleAsync(new ImportBrokerXlsxCommand(taxYear, stream), cancellationToken);
            if (res.IsSuccess)
            {
                var r = res.Value;
                var tyNote = !string.IsNullOrEmpty(r.StatementTaxYear) && !string.Equals(r.StatementTaxYear, taxYear, StringComparison.OrdinalIgnoreCase)
                    ? $" (Note: statement is for FY {r.StatementTaxYear}; active TY is {taxYear}!)"
                    : string.Empty;
                var warnNote = r.Warnings.Count > 0 ? " " + string.Join(" ", r.Warnings) : string.Empty;
                TempData["StatusMessage"] = $"{r.DetectedFormat}: imported {r.Imported.Count} lot(s), skipped {r.DuplicateCount} duplicate(s){tyNote}.{warnNote}";
            }
            else
                TempData["ErrorMessage"] = res.Error!.Message;
            return RedirectToPage();
        }

        using var reader = new StreamReader(csvFile.OpenReadStream());
        var csvRes = await importCsv.HandleAsync(new ImportCapitalGainsCsvCommand(taxYear, await reader.ReadToEndAsync(cancellationToken)), cancellationToken);
        if (csvRes.IsSuccess)
        {
            var r = csvRes.Value;
            var tyNote = !string.IsNullOrEmpty(r.StatementTaxYear) && !string.Equals(r.StatementTaxYear, taxYear, StringComparison.OrdinalIgnoreCase)
                ? $" (Note: statement is for FY {r.StatementTaxYear}; active TY is {taxYear}!)"
                : string.Empty;
            var errNote = r.Errors.Count > 0 ? $"; {r.Errors.Count} error(s)" : string.Empty;
            var warnNote = r.Warnings is { Count: > 0 } ? " " + string.Join(" ", r.Warnings) : string.Empty;
            TempData["StatusMessage"] = $"{r.DetectedFormat}: imported {r.Imported.Count} lot(s), skipped {r.DuplicateCount} duplicate(s){errNote}{tyNote}.{warnNote}";
        }
        else
            TempData["ErrorMessage"] = csvRes.Error!.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddOtherIncomeAsync(
        OtherIncomeType type, DateOnly date, decimal amount, decimal tdsDeducted, string? description, long id,
        [FromServices] ICommandHandler<SaveOtherIncomeCommand, Result<long>> save,
        CancellationToken cancellationToken)
    {
        var taxYear = (await taxYearContext.GetCurrentAsync(cancellationToken)).ToString();
        var result = await save.HandleAsync(new SaveOtherIncomeCommand(
            taxYear, type, date, amount, tdsDeducted, description, Id: id), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? (id > 0 ? "Other income entry updated — recalculated automatically in Tax Calculator." : "Other income entry saved — included automatically in Tax Calculator.")
            : result.Error!.Message;
        return RedirectToPage(null, null, null, "other-income");
    }

    public async Task<IActionResult> OnPostDeleteOtherIncomeAsync(long id, [FromServices] ICommandHandler<DeleteOtherIncomeCommand, Result> delete, CancellationToken cancellationToken)
    {
        await delete.HandleAsync(new DeleteOtherIncomeCommand(id), cancellationToken);
        TempData["StatusMessage"] = "Other income entry removed.";
        return RedirectToPage(null, null, null, "other-income");
    }
}
