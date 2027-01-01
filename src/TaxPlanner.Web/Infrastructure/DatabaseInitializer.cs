using TaxPlanner.Infrastructure;

namespace TaxPlanner.Web.Infrastructure;

/// <summary>Runs SQLite migrations, registers rule profiles and imports the optional local seed at host startup.</summary>
internal sealed partial class DatabaseInitializer(IServiceProvider services, ILogger<DatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        LogInitializing(logger);
        await services.InitializeDataStoreAsync(cancellationToken).ConfigureAwait(false);
        LogReady(logger);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Initializing TaxPlanner data store (migrations, rules, optional local seed).")]
    private static partial void LogInitializing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "TaxPlanner data store initialized.")]
    private static partial void LogReady(ILogger logger);
}
