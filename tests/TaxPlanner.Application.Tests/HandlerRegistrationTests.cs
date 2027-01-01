using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;

namespace TaxPlanner.Application.Tests;

public sealed class HandlerRegistrationTests
{
    [Fact]
    public async Task CommandHandlers_AreResolvedThroughLoggingDecorator()
    {
        await using var provider = BuildProvider(out _);
        await using var scope = provider.CreateAsyncScope();

        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<PingCommand, Result<int>>>();
        var result = await handler.HandleAsync(new PingCommand(41));

        Assert.NotEqual(typeof(PingCommandHandler), handler.GetType());
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public async Task QueryHandlers_AreRegisteredScoped()
    {
        await using var provider = BuildProvider(out _);
        await using var scope = provider.CreateAsyncScope();

        var first = scope.ServiceProvider.GetRequiredService<PingQueryHandler>();
        var second = scope.ServiceProvider.GetRequiredService<PingQueryHandler>();
        var answer = await scope.ServiceProvider.GetRequiredService<IQueryHandler<PingQuery, string>>().HandleAsync(new PingQuery());

        Assert.Same(first, second);
        Assert.Equal("pong", answer);
    }

    [Fact]
    public async Task RejectedResult_IsLoggedAsWarning()
    {
        await using var provider = BuildProvider(out var logs);
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<PingCommand, Result<int>>>().HandleAsync(new PingCommand(-1));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(logs, l => l.Level == LogLevel.Warning && l.Message.Contains("ping.negative", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandlerException_IsLoggedAndRethrown()
    {
        await using var provider = BuildProvider(out var logs);
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ExplodeCommand, Result>>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(new ExplodeCommand()));

        Assert.Contains(logs, l => l.Level == LogLevel.Error && l.Exception is InvalidOperationException);
    }

    [Fact]
    public void FailedResult_ValueAccessThrows()
    {
        Result<int> failed = Error.NotFound("x.missing", "Missing");

        Assert.Throws<InvalidOperationException>(() => failed.Value);
    }

    private static ServiceProvider BuildProvider(out ConcurrentQueue<LogEntry> logs)
    {
        var sink = new ConcurrentQueue<LogEntry>();
        logs = sink;
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new CapturingLoggerProvider(sink)));
        services.AddHandlersFrom(typeof(HandlerRegistrationTests).Assembly);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public sealed record PingCommand(int Value) : ICommand<Result<int>>;

    public sealed record PingQuery : IQuery<string>;

    public sealed record ExplodeCommand : ICommand;

    public sealed class PingCommandHandler : ICommandHandler<PingCommand, Result<int>>
    {
        public Task<Result<int>> HandleAsync(PingCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult<Result<int>>(command.Value < 0
                ? Error.Validation("ping.negative", "Value must be positive")
                : command.Value + 1);
    }

    public sealed class PingQueryHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> HandleAsync(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("pong");
    }

    public sealed class ExplodeCommandHandler : ICommandHandler<ExplodeCommand, Result>
    {
        public Task<Result> HandleAsync(ExplodeCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("boom");
    }

    internal sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLoggerProvider(ConcurrentQueue<LogEntry> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<LogEntry> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                sink.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}