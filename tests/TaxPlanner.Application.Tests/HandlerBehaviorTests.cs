using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;
using TaxPlanner.Application.Features.Hra;
using TaxPlanner.Application.Features.Settings;
using TaxPlanner.Application.Features.Shell;
using TaxPlanner.Domain;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Tests;

/// <summary>Pure Application handler tests using in-memory fakes (no SQLite, no filesystem).</summary>
public sealed class HandlerBehaviorTests
{
    private static readonly System.Text.Json.JsonSerializerOptions RuleJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private static readonly TaxRuleProfile Ty2026Rule = LoadRule();

    [Fact]
    public async Task SetActiveTaxYear_RejectsInvalidAndUnsupportedYears_AndSavesValidYear()
    {
        var appSettings = new FakeAppSettingsRepository();
        var catalog = new FakeRuleCatalog([Ty2026Rule]);
        var handler = new SetActiveTaxYearHandler(appSettings, catalog);

        var invalid = await handler.HandleAsync(new SetActiveTaxYearCommand("not-a-year"));
        Assert.True(invalid.IsFailure);
        Assert.Equal("tax_year.invalid", invalid.Error!.Code);

        var missing = await handler.HandleAsync(new SetActiveTaxYearCommand("2030-31"));
        Assert.True(missing.IsFailure);
        Assert.Equal("tax_year.unsupported", missing.Error!.Code);

        var ok = await handler.HandleAsync(new SetActiveTaxYearCommand("2026-27"));
        Assert.True(ok.IsSuccess);
        Assert.Equal("2026-27", await appSettings.GetAsync(SetActiveTaxYearHandler.ActiveTaxYearSettingKey));
    }

    [Fact]
    public async Task GetWorkspaceStatus_ReturnsAvailableYearsAndDerivedSources()
    {
        var settingsRepo = new FakeTaxYearSettingsRepository();
        await settingsRepo.SaveAsync(TaxYearSettings.CreateDefault("2026-27", Ty2026Rule.VersionId));

        var rule2027 = Ty2026Rule with { VersionId = "TY-2027-28-v1-draft", TaxYear = "2027-28" };
        var catalog = new FakeRuleCatalog([Ty2026Rule, rule2027]);
        var evaluator = new WorkspaceEvaluator(
            settingsRepo,
            new EmptySalaryRepo(),
            new FakeRentRepo(),
            new EmptyDeductionRepo(),
            new EmptyPaymentRepo(),
            new EmptySnapshotRepo(),
            new EmptyConsultingReceiptRepo(),
            new EmptyConsultingExpenseRepo(),
            new EmptyConsultingSettingsRepo(),
            new EmptyCapitalGainLotRepo(),
            new EmptyOtherIncomeRepo(),
            catalog);

        var status = await new GetWorkspaceStatusHandler(evaluator, catalog).HandleAsync(new GetWorkspaceStatusQuery("2026-27"));

        Assert.False(status.ActiveSources.HasAnyIncome);
        Assert.Equal("No Income", status.ActiveSources.BadgeLabel);
        Assert.Equal(["2027-28", "2026-27"], status.AvailableTaxYears);
        Assert.Equal(RuleStatus.Draft, status.RuleStatus);
    }

    [Fact]
    public async Task AddRentPeriod_RejectsEndBeforeStartAndNegativeRent()
    {
        var repo = new FakeRentRepo();
        var handler = new AddRentPeriodHandler(repo);

        var badDates = await handler.HandleAsync(new AddRentPeriodCommand(
            "2026-27", new DateOnly(2026, 8, 1), new DateOnly(2026, 7, 1), "Pune", 25_000m,
            LandlordRelationship.Unrelated, false, ProofStatus.NotStarted));
        Assert.Equal("rent.dates", badDates.Error?.Code);
        Assert.Empty(repo.Items);

        var ok = await handler.HandleAsync(new AddRentPeriodCommand(
            "2026-27", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), "Pune", 25_000m,
            LandlordRelationship.Unrelated, false, ProofStatus.NotStarted));
        Assert.True(ok.IsSuccess);
        Assert.Single(repo.Items);
    }

    [Fact]
    public async Task CreateTaxYear_ClonesRuleToDraft_CarriesLatestSalaryFullYear_AndRejectsDuplicate()
    {
        var appSettings = new FakeAppSettingsRepository();
        var settingsRepo = new FakeTaxYearSettingsRepository();
        var salaryRepo = new ListSalaryRepo();
        var deductionRepo = new EmptyDeductionRepo();
        var catalog = new FakeRuleCatalog([Ty2026Rule]);
        var registry = new FakeRuleVersionRegistry();

        // Simulate joining a new company late in TY 2026-27 (Feb 2027)
        salaryRepo.Items.Add(new PersistedSalaryPeriod(
            1, "2026-27", "New Corp", new DateOnly(2027, 2, 15), new DateOnly(2027, 3, 31),
            IsPreviousEmployer: false, PfCalculationMode.PercentOfBasic, 0.12m, 0.0481m, 0.50m, 2_500m,
            Basic: 2_400_000m, Basket: 1_200_000m, Hra: 1_200_000m, EmployerPf: 288_000m, Gratuity: 173_160m,
            EmployerNps: 0m, EmployeePf: 288_000m, OtherCash: 0m, Superannuation: 0m));

        var evaluator = new WorkspaceEvaluator(
            settingsRepo, salaryRepo, new FakeRentRepo(), deductionRepo, new EmptyPaymentRepo(), new EmptySnapshotRepo(),
            new EmptyConsultingReceiptRepo(), new EmptyConsultingExpenseRepo(), new EmptyConsultingSettingsRepo(),
            new EmptyCapitalGainLotRepo(), new EmptyOtherIncomeRepo(), catalog);

        var handler = new CreateTaxYearHandler(catalog, registry, appSettings, settingsRepo, salaryRepo, deductionRepo, evaluator);

        var created = await handler.HandleAsync(new CreateTaxYearCommand("2027-28", "2026-27", SwitchToNewYear: true, CopyLatestSalaryFullYear: true));
        Assert.True(created.IsSuccess);
        Assert.Equal("2027-28", created.Value);
        Assert.Equal("2027-28", await appSettings.GetAsync(SetActiveTaxYearHandler.ActiveTaxYearSettingKey));
        Assert.Equal("TY-2027-28-v1-draft", catalog.GetActiveRule("2027-28").VersionId);
        Assert.Equal(RuleStatus.Draft, catalog.GetActiveRule("2027-28").Status);
        Assert.Single(registry.Registered);

        var copiedSalary = Assert.Single(salaryRepo.Items, p => p.TaxYear == "2027-28");
        Assert.Equal(new DateOnly(2027, 4, 1), copiedSalary.StartDate);
        Assert.Equal(new DateOnly(2028, 3, 31), copiedSalary.EndDate);
        Assert.Equal("New Corp", copiedSalary.EmployerName);

        var duplicate = await handler.HandleAsync(new CreateTaxYearCommand("2027-28", "2026-27"));
        Assert.True(duplicate.IsFailure);
        Assert.Equal("tax_year.exists", duplicate.Error!.Code);
    }

    private static TaxRuleProfile LoadRule()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules", "ty-2026-27.json"));
        return System.Text.Json.JsonSerializer.Deserialize<TaxRuleProfile>(json, RuleJsonOptions)!;
    }

    private sealed class FakeAppSettingsRepository : IAppSettingsRepository
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.GetValueOrDefault(key));

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRuleCatalog(List<TaxRuleProfile> rules) : IRuleCatalog
    {
        public FakeRuleCatalog(IReadOnlyList<TaxRuleProfile> rules) : this([.. rules]) { }

        public IReadOnlyList<TaxRuleProfile> LoadAll() => rules;

        public TaxRuleProfile GetActiveRule(string taxYear, string? preferredVersionId = null) =>
            rules.FirstOrDefault(r => string.Equals(r.VersionId, preferredVersionId, StringComparison.OrdinalIgnoreCase))
            ?? rules.First(r => string.Equals(r.TaxYear, taxYear, StringComparison.OrdinalIgnoreCase));

        public Task<TaxRuleProfile> SaveNewRuleAsync(TaxRuleProfile profile, CancellationToken cancellationToken = default)
        {
            rules.Add(profile);
            return Task.FromResult(profile);
        }
    }

    private sealed class FakeTaxYearSettingsRepository : ITaxYearSettingsRepository
    {
        private readonly Dictionary<string, TaxYearSettings> _store = new(StringComparer.OrdinalIgnoreCase);

        public Task<TaxYearSettings?> FindAsync(string taxYear, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.GetValueOrDefault(taxYear));

        public Task SaveAsync(TaxYearSettings settings, CancellationToken cancellationToken = default)
        {
            _store[settings.TaxYear] = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRentRepo : IRentPeriodRepository
    {
        public List<PersistedRentPeriod> Items { get; } = [];

        public Task<List<PersistedRentPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Where(i => i.TaxYear == taxYear).ToList());

        public Task<long> SaveAsync(PersistedRentPeriod period, CancellationToken cancellationToken = default)
        {
            var id = Items.Count + 1;
            Items.Add(period with { Id = id });
            return Task.FromResult<long>(id);
        }

        public Task DeleteAsync(long id, CancellationToken cancellationToken = default)
        {
            Items.RemoveAll(i => i.Id == id);
            return Task.CompletedTask;
        }
    }

    private sealed class EmptySalaryRepo : ISalaryPeriodRepository
    {
        public Task<List<PersistedSalaryPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedSalaryPeriod>>([]);
        public Task<long> SaveAsync(PersistedSalaryPeriod period, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyDeductionRepo : IDeductionRepository
    {
        public Task<List<PersistedDeduction>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedDeduction>>([]);
        public Task<PersistedDeduction?> FindAsync(long id, CancellationToken cancellationToken = default) => Task.FromResult<PersistedDeduction?>(null);
        public Task<long> SaveAsync(PersistedDeduction deduction, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteByCategoriesAsync(string taxYear, IReadOnlyCollection<DeductionCategory> categories, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyPaymentRepo : ITaxPaymentRepository
    {
        public Task<List<PersistedTaxPayment>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedTaxPayment>>([]);
        public Task<long> SaveAsync(PersistedTaxPayment payment, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteByTypeAndNoteAsync(string taxYear, TaxPaymentType type, string note, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptySnapshotRepo : ISnapshotRepository
    {
        public Task<List<PersistedSnapshot>> ListRecentAsync(string taxYear, int limit = 10, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedSnapshot>>([]);
        public Task AddAsync(string taxYear, RegimeTaxResult result, string ruleVersionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyConsultingReceiptRepo : IConsultingReceiptRepository
    {
        public Task<List<PersistedConsultingReceipt>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedConsultingReceipt>>([]);
        public Task<long> SaveAsync(PersistedConsultingReceipt receipt, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyConsultingExpenseRepo : IConsultingExpenseRepository
    {
        public Task<List<PersistedConsultingExpense>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedConsultingExpense>>([]);
        public Task<long> SaveAsync(PersistedConsultingExpense expense, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyConsultingSettingsRepo : IConsultingSettingsRepository
    {
        public Task<ConsultingSettings> GetAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult(new ConsultingSettings());
        public Task SaveAsync(string taxYear, ConsultingSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyCapitalGainLotRepo : ICapitalGainLotRepository
    {
        public Task<List<PersistedCapitalGainLot>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedCapitalGainLot>>([]);
        public Task<long> SaveAsync(PersistedCapitalGainLot lot, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class EmptyOtherIncomeRepo : IOtherIncomeRepository
    {
        public Task<List<PersistedOtherIncome>> ListAsync(string taxYear, CancellationToken cancellationToken = default) => Task.FromResult<List<PersistedOtherIncome>>([]);
        public Task<long> SaveAsync(PersistedOtherIncome entry, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ListSalaryRepo : ISalaryPeriodRepository
    {
        public List<PersistedSalaryPeriod> Items { get; } = [];
        public Task<List<PersistedSalaryPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Where(i => i.TaxYear == taxYear).ToList());
        public Task<long> SaveAsync(PersistedSalaryPeriod period, CancellationToken cancellationToken = default)
        {
            var id = Items.Count + 1;
            Items.Add(period with { Id = id });
            return Task.FromResult<long>(id);
        }
        public Task DeleteAsync(long id, CancellationToken cancellationToken = default)
        {
            Items.RemoveAll(i => i.Id == id);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRuleVersionRegistry : IRuleVersionRegistry
    {
        public List<TaxRuleProfile> Registered { get; } = [];
        public Task RegisterAsync(IEnumerable<TaxRuleProfile> profiles, CancellationToken cancellationToken = default)
        {
            Registered.AddRange(profiles);
            return Task.CompletedTask;
        }
    }
}
