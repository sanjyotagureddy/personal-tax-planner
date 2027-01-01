using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class DeductionRepository(DbSession db) : IDeductionRepository
{
    private const string Select = """
        SELECT id, tax_year, category, amount_paid, eligible_amount, is_senior, planning_status, proof_status, note FROM deductions
        """;

    public async Task<List<PersistedDeduction>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>($"{Select} WHERE tax_year = @taxYear ORDER BY category ASC, id ASC", new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => r.ToRecord())];
    }

    public async Task<PersistedDeduction?> FindAsync(long id, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"{Select} WHERE id = @id", new { id }, cancellationToken).ConfigureAwait(false))?.ToRecord();

    public async Task<long> SaveAsync(PersistedDeduction deduction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deduction);
        var args = new
        {
            deduction.Id,
            deduction.TaxYear,
            Category = deduction.Category.ToString(),
            AmountPaid = StorageFormat.Format(deduction.AmountPaid),
            EligibleAmount = StorageFormat.Format(deduction.EligibleAmount),
            IsSenior = deduction.IsSenior ? 1 : 0,
            PlanningStatus = StorageCodes.ToCode(deduction.PlanningStatus),
            ProofStatus = StorageCodes.ToCode(deduction.ProofStatus),
            deduction.Note,
        };

        if (deduction.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE deductions SET category = @Category, amount_paid = @AmountPaid, eligible_amount = @EligibleAmount,
                    is_senior = @IsSenior, planning_status = @PlanningStatus, proof_status = @ProofStatus, note = @Note
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return deduction.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO deductions (tax_year, category, amount_paid, eligible_amount, is_senior, planning_status, proof_status, note)
            VALUES (@TaxYear, @Category, @AmountPaid, @EligibleAmount, @IsSenior, @PlanningStatus, @ProofStatus, @Note);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM deductions WHERE id = @id", new { id }, cancellationToken);

    public Task DeleteByCategoriesAsync(string taxYear, IReadOnlyCollection<DeductionCategory> categories, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync(
            "DELETE FROM deductions WHERE tax_year = @taxYear AND category IN @categories",
            new { taxYear, categories = categories.Select(c => c.ToString()).ToArray() }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string Category { get; set; } = "";
        public string AmountPaid { get; set; } = "0";
        public string EligibleAmount { get; set; } = "0";
        public long IsSenior { get; set; }
        public string PlanningStatus { get; set; } = "";
        public string ProofStatus { get; set; } = "";
        public string Note { get; set; } = "";

        public PersistedDeduction ToRecord() => new(
            Id, TaxYear, Enum.Parse<DeductionCategory>(Category, ignoreCase: true),
            StorageFormat.ParseDecimal(AmountPaid), StorageFormat.ParseDecimal(EligibleAmount), IsSenior != 0,
            StorageCodes.Parse(PlanningStatus, Domain.PlanningStatus.Planned),
            StorageCodes.Parse(ProofStatus, Domain.ProofStatus.NotStarted),
            Note);
    }
}

internal sealed class TaxPaymentRepository(DbSession db) : ITaxPaymentRepository
{
    public async Task<List<PersistedTaxPayment>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, employer_period_id, type, payment_date, amount, notes
            FROM tax_payments WHERE tax_year = @taxYear ORDER BY payment_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedTaxPayment(
            r.Id, r.TaxYear, r.EmployerPeriodId, StorageCodes.Parse(r.Type, TaxPaymentType.Tds),
            StorageFormat.ParseDate(r.PaymentDate), StorageFormat.ParseDecimal(r.Amount), r.Notes))];
    }

    public async Task<long> SaveAsync(PersistedTaxPayment payment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var args = new
        {
            payment.Id,
            payment.TaxYear,
            payment.EmployerPeriodId,
            Type = StorageCodes.ToCode(payment.Type),
            PaymentDate = StorageFormat.Format(payment.Date),
            Amount = StorageFormat.Format(payment.Amount),
            Notes = payment.Notes ?? string.Empty,
        };

        if (payment.Id > 0)
        {
            await db.ExecuteAsync(
                "UPDATE tax_payments SET employer_period_id = @EmployerPeriodId, type = @Type, payment_date = @PaymentDate, amount = @Amount, notes = @Notes WHERE id = @Id",
                args, cancellationToken).ConfigureAwait(false);
            return payment.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO tax_payments (tax_year, employer_period_id, type, payment_date, amount, notes)
            VALUES (@TaxYear, @EmployerPeriodId, @Type, @PaymentDate, @Amount, @Notes);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM tax_payments WHERE id = @id", new { id }, cancellationToken);

    public Task DeleteByTypeAndNoteAsync(string taxYear, TaxPaymentType type, string note, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync(
            "DELETE FROM tax_payments WHERE tax_year = @taxYear AND type = @type AND notes = @note",
            new { taxYear, type = StorageCodes.ToCode(type), note }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public long? EmployerPeriodId { get; set; }
        public string Type { get; set; } = "";
        public string PaymentDate { get; set; } = "";
        public string Amount { get; set; } = "0";
        public string Notes { get; set; } = "";
    }
}

internal sealed class RecommendationStatusRepository(DbSession db, TimeProvider clock) : IRecommendationStatusRepository
{
    public async Task<Dictionary<string, RecommendationStatus>> LoadAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<(string RuleKey, string Status)>(
            "SELECT rule_key, status FROM recommendation_statuses WHERE tax_year = @taxYear", new { taxYear }, cancellationToken).ConfigureAwait(false);
        var map = new Dictionary<string, RecommendationStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, status) in rows)
            map[key] = StorageCodes.Parse(status, RecommendationStatus.Active);
        return map;
    }

    public Task SaveAsync(string taxYear, string ruleKey, RecommendationStatus status, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO recommendation_statuses (tax_year, rule_key, status, updated_at_utc) VALUES (@taxYear, @ruleKey, @status, @now)
            ON CONFLICT(tax_year, rule_key) DO UPDATE SET status = excluded.status, updated_at_utc = excluded.updated_at_utc;
            """,
            new { taxYear, ruleKey, status = StorageCodes.ToCode(status), now = StorageFormat.Timestamp(clock) }, cancellationToken);
}

internal sealed class SnapshotRepository(DbSession db, TimeProvider clock) : ISnapshotRepository
{
    public async Task<List<PersistedSnapshot>> ListRecentAsync(string taxYear, int limit = 10, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, regime, rule_version_id, taxable_income_raw, taxable_income_rounded,
                   total_tax_raw, total_tax_rounded, effective_rate, created_at_utc
            FROM snapshots WHERE tax_year = @taxYear ORDER BY id DESC LIMIT @limit
            """, new { taxYear, limit }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedSnapshot(
            r.Id, r.TaxYear, Enum.Parse<TaxRegime>(r.Regime, ignoreCase: true), r.RuleVersionId,
            StorageFormat.ParseDecimal(r.TaxableIncomeRaw), StorageFormat.ParseDecimal(r.TaxableIncomeRounded),
            StorageFormat.ParseDecimal(r.TotalTaxRaw), StorageFormat.ParseDecimal(r.TotalTaxRounded),
            StorageFormat.ParseDecimal(r.EffectiveRate), r.CreatedAtUtc))];
    }

    public Task AddAsync(string taxYear, RegimeTaxResult result, string ruleVersionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return db.ExecuteAsync(
            """
            INSERT INTO snapshots (tax_year, regime, rule_version_id, taxable_income_raw, taxable_income_rounded,
                                   total_tax_raw, total_tax_rounded, effective_rate, created_at_utc)
            VALUES (@taxYear, @regime, @ruleVersionId, @taxableRaw, @taxableRounded, @taxRaw, @taxRounded, @effective, @now)
            """,
            new
            {
                taxYear,
                regime = result.Regime.ToString(),
                ruleVersionId,
                taxableRaw = StorageFormat.Format(result.TaxableIncomeRaw),
                taxableRounded = StorageFormat.Format(result.TaxableIncomeRounded),
                taxRaw = StorageFormat.Format(result.TotalTaxRaw),
                taxRounded = StorageFormat.Format(result.TotalTaxRounded),
                effective = StorageFormat.Format(result.EffectiveTaxRate),
                now = StorageFormat.Timestamp(clock),
            }, cancellationToken);
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string Regime { get; set; } = "";
        public string RuleVersionId { get; set; } = "";
        public string TaxableIncomeRaw { get; set; } = "0";
        public string TaxableIncomeRounded { get; set; } = "0";
        public string TotalTaxRaw { get; set; } = "0";
        public string TotalTaxRounded { get; set; } = "0";
        public string EffectiveRate { get; set; } = "0";
        public string CreatedAtUtc { get; set; } = "";
    }
}

internal sealed class TaxYearDataRepository(DbSession db) : ITaxYearDataRepository
{
    public async Task<IReadOnlyList<string>> DeleteAllAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var files = await db.QueryAsync<string>("SELECT stored_file_name FROM attachments WHERE tax_year = @taxYear", new { taxYear }, cancellationToken).ConfigureAwait(false);
        await db.ExecuteAsync(
            """
            DELETE FROM salary_periods WHERE tax_year = @taxYear;
            DELETE FROM rent_periods WHERE tax_year = @taxYear;
            DELETE FROM deductions WHERE tax_year = @taxYear;
            DELETE FROM tax_payments WHERE tax_year = @taxYear;
            DELETE FROM scenarios WHERE tax_year = @taxYear;
            DELETE FROM attachments WHERE tax_year = @taxYear;
            DELETE FROM recommendation_statuses WHERE tax_year = @taxYear;
            DELETE FROM snapshots WHERE tax_year = @taxYear;
            DELETE FROM consulting_receipts WHERE tax_year = @taxYear;
            DELETE FROM consulting_expenses WHERE tax_year = @taxYear;
            DELETE FROM consulting_settings WHERE tax_year = @taxYear;
            DELETE FROM capital_gain_lots WHERE tax_year = @taxYear;
            DELETE FROM other_income_entries WHERE tax_year = @taxYear;
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return files;
    }
}