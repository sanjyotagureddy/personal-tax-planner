using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Application.Features.Income;

public sealed record IncomeView(
    string TaxYear,
    TaxRuleProfile Rule,
    ConsultingSettings ConsultingSettings,
    ConsultingCalculationResult ConsultingSummary,
    List<PersistedConsultingReceipt> Receipts,
    List<PersistedConsultingExpense> Expenses,
    List<PersistedCapitalGainLot> CapitalGainLots,
    List<PersistedOtherIncome> OtherIncomeEntries,
    TaxComparisonResult Comparison);

public sealed record GetIncomeQuery(string TaxYear) : IQuery<IncomeView>;

public sealed class GetIncomeHandler(WorkspaceEvaluator evaluator) : IQueryHandler<GetIncomeQuery, IncomeView>
{
    public async Task<IncomeView> HandleAsync(GetIncomeQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var evaluated = await evaluator.EvaluateAsync(query.TaxYear, cancellationToken).ConfigureAwait(false);
        var ws = evaluated.Workspace;
        var rule = evaluated.Input.RuleProfile;
        var cs = ws.ConsultingSettings ?? new ConsultingSettings();
        var receipts = ws.ConsultingReceipts ?? [];
        var expenses = ws.ConsultingExpenses ?? [];
        var summary = evaluated.Result.ConsultingSummary
            ?? ConsultingCalculator.Calculate(
                query.TaxYear,
                [.. receipts.Select(r => r.ToEngineModel())],
                [.. expenses.Select(e => e.ToEngineModel())],
                cs,
                rule);

        return new IncomeView(
            query.TaxYear,
            rule,
            cs,
            summary,
            receipts,
            expenses,
            ws.CapitalGainLots ?? [],
            ws.OtherIncomeEntries ?? [],
            evaluated.Result);
    }
}

public sealed record SaveConsultingReceiptCommand(
    string TaxYear,
    string ClientName,
    DateOnly InvoiceDate,
    DateOnly? ReceivedDate,
    decimal AmountBeforeGst,
    decimal GstAmount,
    decimal TdsDeducted,
    ReceiptMode ReceiptMode,
    GstSupplyType SupplyType,
    string? Note,
    long Id = 0) : ICommand<Result<long>>;

public sealed class SaveConsultingReceiptHandler(IConsultingReceiptRepository repo)
    : ICommandHandler<SaveConsultingReceiptCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(SaveConsultingReceiptCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.ClientName))
            return Error.Validation("receipt.client", "Client name is required.");
        if (command.AmountBeforeGst < 0m || command.GstAmount < 0m || command.TdsDeducted < 0m)
            return Error.Validation("receipt.amount", "Amounts cannot be negative.");

        return await repo.SaveAsync(new PersistedConsultingReceipt(
            command.Id, command.TaxYear, command.ClientName.Trim(), command.InvoiceDate, command.ReceivedDate,
            command.AmountBeforeGst, command.GstAmount, command.TdsDeducted, command.ReceiptMode,
            command.SupplyType, command.Note?.Trim() ?? string.Empty), cancellationToken).ConfigureAwait(false);
    }
}

public sealed record DeleteConsultingReceiptCommand(long Id) : ICommand;

public sealed class DeleteConsultingReceiptHandler(IConsultingReceiptRepository repo)
    : ICommandHandler<DeleteConsultingReceiptCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteConsultingReceiptCommand command, CancellationToken cancellationToken = default)
    {
        await repo.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record SaveConsultingExpenseCommand(
    string TaxYear,
    string Category,
    DateOnly ExpenseDate,
    decimal Amount,
    bool IsDepreciation,
    string? Note,
    long Id = 0) : ICommand<Result<long>>;

public sealed class SaveConsultingExpenseHandler(IConsultingExpenseRepository repo)
    : ICommandHandler<SaveConsultingExpenseCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(SaveConsultingExpenseCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.Category))
            return Error.Validation("expense.category", "Expense category is required.");
        if (command.Amount < 0m)
            return Error.Validation("expense.amount", "Expense amount cannot be negative.");

        return await repo.SaveAsync(new PersistedConsultingExpense(
            command.Id, command.TaxYear, command.Category.Trim(), command.ExpenseDate, command.Amount,
            command.IsDepreciation, command.Note?.Trim() ?? string.Empty), cancellationToken).ConfigureAwait(false);
    }
}

public sealed record DeleteConsultingExpenseCommand(long Id) : ICommand;

public sealed class DeleteConsultingExpenseHandler(IConsultingExpenseRepository repo)
    : ICommandHandler<DeleteConsultingExpenseCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteConsultingExpenseCommand command, CancellationToken cancellationToken = default)
    {
        await repo.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record UpdateConsultingSettingsCommand(
    string TaxYear,
    ConsultingMethod Method,
    decimal? DeclaredProfitOverride,
    bool IsGstRegistered,
    bool IsQrmpFiler,
    bool IsSpecialCategoryState,
    bool HasOptedOutToOldRegime,
    bool HasUsedOneTimeSwitchBack) : ICommand;

public sealed class UpdateConsultingSettingsHandler(IConsultingSettingsRepository repo)
    : ICommandHandler<UpdateConsultingSettingsCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateConsultingSettingsCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await repo.SaveAsync(command.TaxYear, new ConsultingSettings(
            command.Method,
            command.DeclaredProfitOverride.HasValue ? Math.Max(0m, command.DeclaredProfitOverride.Value) : null,
            command.IsGstRegistered,
            command.IsQrmpFiler,
            command.IsSpecialCategoryState,
            command.HasOptedOutToOldRegime,
            command.HasUsedOneTimeSwitchBack), cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record SaveCapitalGainLotCommand(
    string TaxYear,
    AssetCategory AssetCategory,
    string SecurityName,
    DateOnly BuyDate,
    DateOnly? SellDate,
    decimal BuyCost,
    decimal SaleValue,
    decimal? FairMarketValue2018,
    decimal TransferExpenses,
    decimal Units,
    string? Note,
    long Id = 0) : ICommand<Result<long>>;

public sealed class SaveCapitalGainLotHandler(ICapitalGainLotRepository repo)
    : ICommandHandler<SaveCapitalGainLotCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(SaveCapitalGainLotCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.SecurityName))
            return Error.Validation("cg.security", "Security / fund name is required.");
        if (command.SellDate.HasValue && command.SellDate.Value < command.BuyDate)
            return Error.Validation("cg.dates", "Sell date cannot be before buy date.");
        if (command.BuyCost < 0m || command.SaleValue < 0m || command.TransferExpenses < 0m)
            return Error.Validation("cg.amount", "Amounts cannot be negative.");

        return await repo.SaveAsync(new PersistedCapitalGainLot(
            command.Id, command.TaxYear, command.AssetCategory, command.SecurityName.Trim(),
            command.BuyDate, command.SellDate, command.BuyCost, command.SaleValue,
            command.FairMarketValue2018, command.TransferExpenses, command.Units,
            command.Note?.Trim() ?? string.Empty), cancellationToken).ConfigureAwait(false);
    }
}

public sealed record DeleteCapitalGainLotCommand(long Id) : ICommand;

public sealed class DeleteCapitalGainLotHandler(ICapitalGainLotRepository repo)
    : ICommandHandler<DeleteCapitalGainLotCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteCapitalGainLotCommand command, CancellationToken cancellationToken = default)
    {
        await repo.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record SaveOtherIncomeCommand(
    string TaxYear,
    OtherIncomeType Type,
    DateOnly Date,
    decimal Amount,
    decimal TdsDeducted,
    string? Description,
    long Id = 0,
    TaxPlanner.Domain.Income.HousePropertyDetails? HouseProperty = null) : ICommand<Result<long>>;

public sealed class SaveOtherIncomeHandler(IOtherIncomeRepository repo)
    : ICommandHandler<SaveOtherIncomeCommand, Result<long>>
{
    public async Task<Result<long>> HandleAsync(SaveOtherIncomeCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Amount < 0m || command.TdsDeducted < 0m)
            return Error.Validation("other.amount", "Amounts cannot be negative.");
        if (command.Type == OtherIncomeType.HouseProperty
            && (command.HouseProperty is not { } property || property.MunicipalTaxesPaid < 0m
                || property.LoanInterest < 0m || property.OwnershipPercent <= 0m || property.OwnershipPercent > 100m))
            return Error.Validation("property.inputs", "Enter non-negative property amounts and ownership greater than 0 and at most 100 percent.");
        if (command.Type != OtherIncomeType.HouseProperty && command.HouseProperty is not null)
            return Error.Validation("property.type", "Property inputs require the house-property income type.");

        return await repo.SaveAsync(new PersistedOtherIncome(
            command.Id, command.TaxYear, command.Type, command.Date, command.Amount, command.TdsDeducted,
            command.Description?.Trim() ?? string.Empty, command.HouseProperty), cancellationToken).ConfigureAwait(false);
    }
}

public sealed record DeleteOtherIncomeCommand(long Id) : ICommand;

public sealed class DeleteOtherIncomeHandler(IOtherIncomeRepository repo)
    : ICommandHandler<DeleteOtherIncomeCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteOtherIncomeCommand command, CancellationToken cancellationToken = default)
    {
        await repo.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

public sealed record ImportCapitalGainsCsvCommand(string TaxYear, string CsvContent) : ICommand<Result<CapitalGainsCsvImportResult>>;

public sealed class ImportCapitalGainsCsvHandler(ICapitalGainLotRepository repo)
    : ICommandHandler<ImportCapitalGainsCsvCommand, Result<CapitalGainsCsvImportResult>>
{
    public async Task<Result<CapitalGainsCsvImportResult>> HandleAsync(ImportCapitalGainsCsvCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var existing = await repo.ListAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        var parsed = CapitalGainsCalculator.ImportCsv(command.CsvContent, existing.Select(e => e.ToEngineModel()));
        foreach (var lot in parsed.Imported)
        {
            await repo.SaveAsync(new PersistedCapitalGainLot(
                0, command.TaxYear, lot.AssetCategory, lot.SecurityName, lot.BuyDate, lot.SellDate,
                lot.BuyCost, lot.SaleValue, lot.FairMarketValue2018, lot.TransferExpenses, lot.Units, lot.Note),
                cancellationToken).ConfigureAwait(false);
        }
        return parsed;
    }
}

public sealed record ImportBrokerXlsxCommand(string TaxYear, Stream XlsxStream) : ICommand<Result<BrokerImportResult>>;

public sealed class ImportBrokerXlsxHandler(ICapitalGainLotRepository repo, IBrokerStatementImporter importer)
    : ICommandHandler<ImportBrokerXlsxCommand, Result<BrokerImportResult>>
{
    public async Task<Result<BrokerImportResult>> HandleAsync(ImportBrokerXlsxCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var existing = await repo.ListAsync(command.TaxYear, cancellationToken).ConfigureAwait(false);
        var parsed = importer.ImportXlsx(command.XlsxStream, existing.Select(e => e.ToEngineModel()));
        foreach (var lot in parsed.Imported)
        {
            await repo.SaveAsync(new PersistedCapitalGainLot(
                0, command.TaxYear, lot.AssetCategory, lot.SecurityName, lot.BuyDate, lot.SellDate,
                lot.BuyCost, lot.SaleValue, lot.FairMarketValue2018, lot.TransferExpenses, lot.Units, lot.Note),
                cancellationToken).ConfigureAwait(false);
        }
        return parsed;
    }
}
