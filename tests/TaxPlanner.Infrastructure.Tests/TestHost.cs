using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Infrastructure;
using TaxPlanner.Infrastructure.Persistence;
using TaxPlanner.Infrastructure.Persistence.Migrations;

namespace TaxPlanner.Infrastructure.Tests;

/// <summary>Real Application + Infrastructure wiring over a throw-away SQLite database, with a fixed clock.</summary>
internal sealed class TestHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    private TestHost(ServiceProvider provider, string dataDirectory)
    {
        _provider = provider;
        DataDirectory = dataDirectory;
    }

    public string DataDirectory { get; }

    public string AttachmentsDirectory => _provider.GetRequiredService<DataStoreOptions>().AttachmentsDirectory;

    public static async Task<TestHost> StartAsync(DateTimeOffset? now = null)
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), $"taxplanner-tests-{Guid.NewGuid():N}");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(now ?? new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero)));
        services.AddApplication();
        services.AddInfrastructure(dataDirectory, Path.Combine(AppContext.BaseDirectory, "rules"));
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MigrationRunner>().MigrateAsync();
        return new TestHost(provider, dataDirectory);
    }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    /// <summary>Runs a callback inside its own DI scope, like a web request.</summary>
    public async Task<TResult> InScopeAsync<TResult>(Func<IServiceProvider, Task<TResult>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>Runs a query in its own DI scope, like a web request.</summary>
    public async Task<TResult> QueryAsync<TResult>(IQuery<TResult> query)
    {
        await using var scope = _provider.CreateAsyncScope();
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return await (Task<TResult>)handlerType.GetMethod("HandleAsync")!.Invoke(handler, [query, CancellationToken.None])!;
    }

    /// <summary>Runs a command in its own DI scope, like a web request.</summary>
    public async Task<TResult> SendAsync<TResult>(ICommand<TResult> command)
    {
        await using var scope = _provider.CreateAsyncScope();
        var handlerType = typeof(ICommandHandler<,>).MakeGenericType(command.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return await (Task<TResult>)handlerType.GetMethod("HandleAsync")!.Invoke(handler, [command, CancellationToken.None])!;
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataDirectory))
            Directory.Delete(DataDirectory, recursive: true);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}