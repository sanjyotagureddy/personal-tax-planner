using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class ScenarioRepository(DbSession db) : IScenarioRepository
{
    private const string Select = """
        SELECT id, tax_year, name, basis, hike_percent, target_amount, component_mode, lock_gratuity, balancing_component,
               effective_date, bonus_label, bonus_amount, employer_nps_rate_percent, created_at_utc,
               locked_basic, locked_hra, locked_employer_pf
        FROM scenarios
        """;

    public async Task<List<PersistedScenario>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>($"{Select} WHERE tax_year = @taxYear ORDER BY id DESC", new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => r.ToRecord())];
    }

    public async Task<PersistedScenario?> FindAsync(long id, CancellationToken cancellationToken = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"{Select} WHERE id = @id", new { id }, cancellationToken).ConfigureAwait(false))?.ToRecord();

    public async Task<long> SaveAsync(PersistedScenario scenario, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var args = new
        {
            scenario.Id,
            scenario.TaxYear,
            scenario.Name,
            Basis = scenario.Basis.ToString(),
            HikePercent = StorageFormat.Format(scenario.HikePercent),
            TargetAmount = StorageFormat.Format(scenario.TargetAmount),
            ComponentMode = scenario.ComponentMode.ToString(),
            LockGratuity = scenario.LockGratuity ? 1 : 0,
            BalancingComponent = scenario.BalancingComponent.ToString(),
            EffectiveDate = StorageFormat.Format(scenario.EffectiveDate),
            BonusLabel = scenario.BonusLabel ?? string.Empty,
            BonusAmount = StorageFormat.Format(scenario.BonusAmount),
            EmployerNpsRatePercent = StorageFormat.Format(scenario.EmployerNpsRatePercent),
            scenario.CreatedAtUtc,
            LockedBasic = StorageFormat.Format(scenario.LockedBasic),
            LockedHra = StorageFormat.Format(scenario.LockedHra),
            LockedEmployerPf = StorageFormat.Format(scenario.LockedEmployerPf),
        };

        if (scenario.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE scenarios SET name = @Name, basis = @Basis, hike_percent = @HikePercent, target_amount = @TargetAmount,
                    component_mode = @ComponentMode, lock_gratuity = @LockGratuity, balancing_component = @BalancingComponent,
                    effective_date = @EffectiveDate, bonus_label = @BonusLabel, bonus_amount = @BonusAmount,
                    employer_nps_rate_percent = @EmployerNpsRatePercent, locked_basic = @LockedBasic, locked_hra = @LockedHra,
                    locked_employer_pf = @LockedEmployerPf
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return scenario.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO scenarios (tax_year, name, basis, hike_percent, target_amount, component_mode, lock_gratuity,
                balancing_component, effective_date, bonus_label, bonus_amount, employer_nps_rate_percent, created_at_utc,
                locked_basic, locked_hra, locked_employer_pf)
            VALUES (@TaxYear, @Name, @Basis, @HikePercent, @TargetAmount, @ComponentMode, @LockGratuity,
                @BalancingComponent, @EffectiveDate, @BonusLabel, @BonusAmount, @EmployerNpsRatePercent, @CreatedAtUtc,
                @LockedBasic, @LockedHra, @LockedEmployerPf);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task RenameAsync(long id, string name, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("UPDATE scenarios SET name = @name WHERE id = @id", new { id, name }, cancellationToken);

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM scenarios WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string Name { get; set; } = "";
        public string Basis { get; set; } = "";
        public string? HikePercent { get; set; }
        public string? TargetAmount { get; set; }
        public string ComponentMode { get; set; } = "";
        public long LockGratuity { get; set; }
        public string BalancingComponent { get; set; } = "";
        public string? EffectiveDate { get; set; }
        public string BonusLabel { get; set; } = "";
        public string BonusAmount { get; set; } = "0";
        public string EmployerNpsRatePercent { get; set; } = "0";
        public string CreatedAtUtc { get; set; } = "";
        public string? LockedBasic { get; set; }
        public string? LockedHra { get; set; }
        public string? LockedEmployerPf { get; set; }

        public PersistedScenario ToRecord() => new(
            Id, TaxYear, Name,
            Enum.Parse<HikeBasis>(Basis, ignoreCase: true),
            StorageFormat.ParseNullableDecimal(HikePercent),
            StorageFormat.ParseNullableDecimal(TargetAmount),
            Enum.Parse<ComponentMode>(ComponentMode, ignoreCase: true),
            LockGratuity != 0,
            Enum.Parse<SalaryComponentCode>(BalancingComponent, ignoreCase: true),
            StorageFormat.ParseNullableDate(EffectiveDate),
            BonusLabel,
            StorageFormat.ParseDecimal(BonusAmount),
            StorageFormat.ParseDecimal(EmployerNpsRatePercent),
            CreatedAtUtc,
            StorageFormat.ParseNullableDecimal(LockedBasic),
            StorageFormat.ParseNullableDecimal(LockedHra),
            StorageFormat.ParseNullableDecimal(LockedEmployerPf));
    }
}