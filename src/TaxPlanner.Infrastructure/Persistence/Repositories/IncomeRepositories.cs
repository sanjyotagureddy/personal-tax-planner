using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class ConsultingReceiptRepository(DbSession db) : IConsultingReceiptRepository
{
    public async Task<List<PersistedConsultingReceipt>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, client_name, invoice_date, received_date, amount_before_gst, gst_amount,
                   tds_deducted, receipt_mode, supply_type, note
            FROM consulting_receipts WHERE tax_year = @taxYear ORDER BY invoice_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedConsultingReceipt(
            r.Id, r.TaxYear, r.ClientName, StorageFormat.ParseDate(r.InvoiceDate),
            string.IsNullOrWhiteSpace(r.ReceivedDate) ? null : StorageFormat.ParseDate(r.ReceivedDate),
            StorageFormat.ParseDecimal(r.AmountBeforeGst), StorageFormat.ParseDecimal(r.GstAmount),
            StorageFormat.ParseDecimal(r.TdsDeducted),
            Enum.TryParse<ReceiptMode>(r.ReceiptMode, true, out var mode) ? mode : ReceiptMode.BankTransfer,
            Enum.TryParse<GstSupplyType>(r.SupplyType, true, out var supply) ? supply : GstSupplyType.Domestic,
            r.Note))];
    }

    public async Task<long> SaveAsync(PersistedConsultingReceipt receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var args = new
        {
            receipt.Id,
            receipt.TaxYear,
            receipt.ClientName,
            InvoiceDate = StorageFormat.Format(receipt.InvoiceDate),
            ReceivedDate = receipt.ReceivedDate.HasValue ? StorageFormat.Format(receipt.ReceivedDate.Value) : null,
            AmountBeforeGst = StorageFormat.Format(receipt.AmountBeforeGst),
            GstAmount = StorageFormat.Format(receipt.GstAmount),
            TdsDeducted = StorageFormat.Format(receipt.TdsDeducted),
            ReceiptMode = receipt.ReceiptMode.ToString(),
            SupplyType = receipt.SupplyType.ToString(),
            Note = receipt.Note ?? string.Empty,
        };

        if (receipt.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE consulting_receipts SET client_name = @ClientName, invoice_date = @InvoiceDate,
                    received_date = @ReceivedDate, amount_before_gst = @AmountBeforeGst, gst_amount = @GstAmount,
                    tds_deducted = @TdsDeducted, receipt_mode = @ReceiptMode, supply_type = @SupplyType, note = @Note
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return receipt.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO consulting_receipts (
                tax_year, client_name, invoice_date, received_date, amount_before_gst, gst_amount,
                tds_deducted, receipt_mode, supply_type, note)
            VALUES (@TaxYear, @ClientName, @InvoiceDate, @ReceivedDate, @AmountBeforeGst, @GstAmount,
                    @TdsDeducted, @ReceiptMode, @SupplyType, @Note);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM consulting_receipts WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string ClientName { get; set; } = "";
        public string InvoiceDate { get; set; } = "";
        public string? ReceivedDate { get; set; }
        public string AmountBeforeGst { get; set; } = "0";
        public string GstAmount { get; set; } = "0";
        public string TdsDeducted { get; set; } = "0";
        public string ReceiptMode { get; set; } = "";
        public string SupplyType { get; set; } = "";
        public string Note { get; set; } = "";
    }
}

internal sealed class ConsultingExpenseRepository(DbSession db) : IConsultingExpenseRepository
{
    public async Task<List<PersistedConsultingExpense>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, category, expense_date, amount, is_depreciation, note
            FROM consulting_expenses WHERE tax_year = @taxYear ORDER BY expense_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedConsultingExpense(
            r.Id, r.TaxYear, r.Category, StorageFormat.ParseDate(r.ExpenseDate),
            StorageFormat.ParseDecimal(r.Amount), r.IsDepreciation != 0, r.Note))];
    }

    public async Task<long> SaveAsync(PersistedConsultingExpense expense, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expense);
        var args = new
        {
            expense.Id,
            expense.TaxYear,
            expense.Category,
            ExpenseDate = StorageFormat.Format(expense.ExpenseDate),
            Amount = StorageFormat.Format(expense.Amount),
            IsDepreciation = expense.IsDepreciation ? 1 : 0,
            Note = expense.Note ?? string.Empty,
        };

        if (expense.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE consulting_expenses SET category = @Category, expense_date = @ExpenseDate,
                    amount = @Amount, is_depreciation = @IsDepreciation, note = @Note
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return expense.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO consulting_expenses (tax_year, category, expense_date, amount, is_depreciation, note)
            VALUES (@TaxYear, @Category, @ExpenseDate, @Amount, @IsDepreciation, @Note);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM consulting_expenses WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string Category { get; set; } = "";
        public string ExpenseDate { get; set; } = "";
        public string Amount { get; set; } = "0";
        public long IsDepreciation { get; set; }
        public string Note { get; set; } = "";
    }
}

internal sealed class ConsultingSettingsRepository(DbSession db) : IConsultingSettingsRepository
{
    public async Task<ConsultingSettings> GetAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            """
            SELECT tax_year, method, declared_profit_override, is_gst_registered, is_qrmp_filer,
                   is_special_category_state, has_opted_out_to_old_regime, has_used_one_time_switch_back
            FROM consulting_settings WHERE tax_year = @taxYear
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return row is null
            ? new ConsultingSettings()
            : new ConsultingSettings(
                Enum.TryParse<ConsultingMethod>(row.Method, true, out var m) ? m : ConsultingMethod.PresumptiveSec58,
                string.IsNullOrWhiteSpace(row.DeclaredProfitOverride) ? null : StorageFormat.ParseDecimal(row.DeclaredProfitOverride),
                row.IsGstRegistered != 0,
                row.IsQrmpFiler != 0,
                row.IsSpecialCategoryState != 0,
                row.HasOptedOutToOldRegime != 0,
                row.HasUsedOneTimeSwitchBack != 0);
    }

    public Task SaveAsync(string taxYear, ConsultingSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return db.ExecuteAsync(
            """
            INSERT INTO consulting_settings (
                tax_year, method, declared_profit_override, is_gst_registered, is_qrmp_filer,
                is_special_category_state, has_opted_out_to_old_regime, has_used_one_time_switch_back)
            VALUES (@taxYear, @Method, @DeclaredProfitOverride, @IsGstRegistered, @IsQrmpFiler,
                    @IsSpecialCategoryState, @HasOptedOutToOldRegime, @HasUsedOneTimeSwitchBack)
            ON CONFLICT(tax_year) DO UPDATE SET
                method = excluded.method,
                declared_profit_override = excluded.declared_profit_override,
                is_gst_registered = excluded.is_gst_registered,
                is_qrmp_filer = excluded.is_qrmp_filer,
                is_special_category_state = excluded.is_special_category_state,
                has_opted_out_to_old_regime = excluded.has_opted_out_to_old_regime,
                has_used_one_time_switch_back = excluded.has_used_one_time_switch_back;
            """,
            new
            {
                taxYear,
                Method = settings.Method.ToString(),
                DeclaredProfitOverride = settings.DeclaredProfitOverride.HasValue ? StorageFormat.Format(settings.DeclaredProfitOverride.Value) : null,
                IsGstRegistered = settings.IsGstRegistered ? 1 : 0,
                IsQrmpFiler = settings.IsQrmpFiler ? 1 : 0,
                IsSpecialCategoryState = settings.IsSpecialCategoryState ? 1 : 0,
                HasOptedOutToOldRegime = settings.HasOptedOutToOldRegime ? 1 : 0,
                HasUsedOneTimeSwitchBack = settings.HasUsedOneTimeSwitchBack ? 1 : 0,
            }, cancellationToken);
    }

    private sealed class Row
    {
        public string TaxYear { get; set; } = "";
        public string Method { get; set; } = "";
        public string? DeclaredProfitOverride { get; set; }
        public long IsGstRegistered { get; set; }
        public long IsQrmpFiler { get; set; }
        public long IsSpecialCategoryState { get; set; }
        public long HasOptedOutToOldRegime { get; set; }
        public long HasUsedOneTimeSwitchBack { get; set; }
    }
}

internal sealed class CapitalGainLotRepository(DbSession db) : ICapitalGainLotRepository
{
    public async Task<List<PersistedCapitalGainLot>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, asset_category, security_name, buy_date, sell_date,
                   buy_cost, sale_value, fmv_2018, transfer_expenses, units, note
            FROM capital_gain_lots WHERE tax_year = @taxYear ORDER BY buy_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedCapitalGainLot(
            r.Id, r.TaxYear,
            Enum.TryParse<AssetCategory>(r.AssetCategory, true, out var cat) ? cat : AssetCategory.EquityMutualFund,
            r.SecurityName, StorageFormat.ParseDate(r.BuyDate),
            string.IsNullOrWhiteSpace(r.SellDate) ? null : StorageFormat.ParseDate(r.SellDate),
            StorageFormat.ParseDecimal(r.BuyCost), StorageFormat.ParseDecimal(r.SaleValue),
            string.IsNullOrWhiteSpace(r.Fmv2018) ? null : StorageFormat.ParseDecimal(r.Fmv2018),
            StorageFormat.ParseDecimal(r.TransferExpenses), StorageFormat.ParseDecimal(r.Units), r.Note))];
    }

    public async Task<long> SaveAsync(PersistedCapitalGainLot lot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lot);
        var args = new
        {
            lot.Id,
            lot.TaxYear,
            AssetCategory = lot.AssetCategory.ToString(),
            lot.SecurityName,
            BuyDate = StorageFormat.Format(lot.BuyDate),
            SellDate = lot.SellDate.HasValue ? StorageFormat.Format(lot.SellDate.Value) : null,
            BuyCost = StorageFormat.Format(lot.BuyCost),
            SaleValue = StorageFormat.Format(lot.SaleValue),
            Fmv2018 = lot.FairMarketValue2018.HasValue ? StorageFormat.Format(lot.FairMarketValue2018.Value) : null,
            TransferExpenses = StorageFormat.Format(lot.TransferExpenses),
            Units = StorageFormat.Format(lot.Units),
            Note = lot.Note ?? string.Empty,
        };

        if (lot.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE capital_gain_lots SET asset_category = @AssetCategory, security_name = @SecurityName,
                    buy_date = @BuyDate, sell_date = @SellDate, buy_cost = @BuyCost, sale_value = @SaleValue,
                    fmv_2018 = @Fmv2018, transfer_expenses = @TransferExpenses, units = @Units, note = @Note
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return lot.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO capital_gain_lots (
                tax_year, asset_category, security_name, buy_date, sell_date,
                buy_cost, sale_value, fmv_2018, transfer_expenses, units, note)
            VALUES (@TaxYear, @AssetCategory, @SecurityName, @BuyDate, @SellDate,
                    @BuyCost, @SaleValue, @Fmv2018, @TransferExpenses, @Units, @Note);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM capital_gain_lots WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string AssetCategory { get; set; } = "";
        public string SecurityName { get; set; } = "";
        public string BuyDate { get; set; } = "";
        public string? SellDate { get; set; }
        public string BuyCost { get; set; } = "0";
        public string SaleValue { get; set; } = "0";
        public string? Fmv2018 { get; set; }
        public string TransferExpenses { get; set; } = "0";
        public string Units { get; set; } = "0";
        public string Note { get; set; } = "";
    }
}

internal sealed class OtherIncomeRepository(DbSession db) : IOtherIncomeRepository
{
    public async Task<List<PersistedOtherIncome>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, type, entry_date, amount, tds_deducted, description, house_property_json
            FROM other_income_entries WHERE tax_year = @taxYear ORDER BY entry_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedOtherIncome(
            r.Id, r.TaxYear,
            Enum.TryParse<OtherIncomeType>(r.Type, true, out var t) ? t : OtherIncomeType.OtherSlab,
            StorageFormat.ParseDate(r.EntryDate), StorageFormat.ParseDecimal(r.Amount),
            StorageFormat.ParseDecimal(r.TdsDeducted), r.Description,
            r.HousePropertyJson is null ? null
                : System.Text.Json.JsonSerializer.Deserialize<TaxPlanner.Domain.Income.HousePropertyDetails>(r.HousePropertyJson, StorageJson.Options)))];
    }

    public async Task<long> SaveAsync(PersistedOtherIncome entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var args = new
        {
            entry.Id,
            entry.TaxYear,
            Type = entry.Type.ToString(),
            EntryDate = StorageFormat.Format(entry.Date),
            Amount = StorageFormat.Format(entry.Amount),
            TdsDeducted = StorageFormat.Format(entry.TdsDeducted),
            Description = entry.Description ?? string.Empty,
            HousePropertyJson = entry.HouseProperty is null ? null
                : System.Text.Json.JsonSerializer.Serialize(entry.HouseProperty, StorageJson.Options),
        };

        if (entry.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE other_income_entries SET type = @Type, entry_date = @EntryDate,
                    amount = @Amount, tds_deducted = @TdsDeducted, description = @Description,
                    house_property_json = @HousePropertyJson
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return entry.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO other_income_entries (tax_year, type, entry_date, amount, tds_deducted, description, house_property_json)
            VALUES (@TaxYear, @Type, @EntryDate, @Amount, @TdsDeducted, @Description, @HousePropertyJson);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM other_income_entries WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string Type { get; set; } = "";
        public string EntryDate { get; set; } = "";
        public string Amount { get; set; } = "0";
        public string TdsDeducted { get; set; } = "0";
        public string Description { get; set; } = "";
        public string? HousePropertyJson { get; set; }
    }
}
