using Microsoft.Extensions.DependencyInjection;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Infrastructure.Persistence;
using TaxPlanner.Infrastructure.Persistence.Migrations;
using TaxPlanner.Infrastructure.Persistence.Repositories;
using TaxPlanner.Infrastructure.Rules;

namespace TaxPlanner.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registers SQLite persistence (scoped session/unit of work, repositories, migrations) and file-based tax rules.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string dataDirectory, string rulesDirectory)
    {
        var store = DataStoreOptions.Create(dataDirectory);
        services.AddSingleton(store);
        services.AddSingleton(_ => new PersonStoreCatalog(store));
        services.AddScoped<IDataStoreInfo, DataStoreInfo>();
        services.AddScoped<SqliteConnectionFactory>();
        services.AddScoped<MigrationRunner>();
        services.AddSingleton<IBackupCodec, BackupCodec>();
        services.AddSingleton<IBrokerStatementImporter, StatementImports.BrokerStatementImporter>();
        services.AddSingleton<IRuleCatalog>(_ => new FileRuleCatalog(rulesDirectory));

        services.AddScoped<DbSession>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<DbSession>());
        services.AddScoped<ITaxYearContext, TaxYearContext>();
        services.AddScoped<ITaxYearSettingsRepository, TaxYearSettingsRepository>();
        services.AddScoped<IAppSettingsRepository, AppSettingsRepository>();
        services.AddScoped<ISalaryPeriodRepository, SalaryPeriodRepository>();
        services.AddScoped<ISalaryComponentRepository, SalaryComponentRepository>();
        services.AddScoped<IRentPeriodRepository, RentPeriodRepository>();
        services.AddScoped<IDeductionRepository, DeductionRepository>();
        services.AddScoped<ITaxPaymentRepository, TaxPaymentRepository>();
        services.AddScoped<IScenarioRepository, ScenarioRepository>();
        services.AddScoped<IAttachmentRepository, AttachmentRepository>();
        services.AddScoped<IRecommendationStatusRepository, RecommendationStatusRepository>();
        services.AddScoped<ISnapshotRepository, SnapshotRepository>();
        services.AddScoped<ITaxYearDataRepository, TaxYearDataRepository>();
        services.AddScoped<IConsultingReceiptRepository, ConsultingReceiptRepository>();
        services.AddScoped<IConsultingExpenseRepository, ConsultingExpenseRepository>();
        services.AddScoped<IConsultingSettingsRepository, ConsultingSettingsRepository>();
        services.AddScoped<ICapitalGainLotRepository, CapitalGainLotRepository>();
        services.AddScoped<IOtherIncomeRepository, OtherIncomeRepository>();
        services.AddScoped<ITaxpayerProfileRepository, TaxpayerProfileRepository>();
        services.AddScoped<RuleVersionRegistrar>();
        services.AddScoped<IRuleVersionRegistry>(sp => sp.GetRequiredService<RuleVersionRegistrar>());
        services.AddScoped<LocalSeedImporter>();
        return services;
    }

    /// <summary>Migrates the schema, records rule versions and imports the optional local seed file.</summary>
    public static async Task InitializeDataStoreAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<MigrationRunner>().MigrateAsync(cancellationToken).ConfigureAwait(false);
        var catalog = sp.GetRequiredService<IRuleCatalog>();
        var defaultTaxYear = TaxYearContext.LatestRuleYear(catalog).ToString();

        await sp.GetRequiredService<RuleVersionRegistrar>().RegisterAsync(catalog.LoadAll(), cancellationToken).ConfigureAwait(false);
        await sp.GetRequiredService<LocalSeedImporter>().ImportIfEmptyAsync(
            Path.Combine(sp.GetRequiredService<DataStoreOptions>().DataDirectory, "seed.local.json"),
            defaultTaxYear,
            catalog.GetActiveRule(defaultTaxYear).VersionId,
            cancellationToken).ConfigureAwait(false);
    }
}