using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TaxPlanner.Application.Abstractions;

/// <summary>Logs duration and outcome of every command; registered automatically around each handler.</summary>
internal sealed partial class LoggingCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    ILogger<LoggingCommandHandlerDecorator<TCommand, TResult>> logger)
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    public async Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await inner.HandleAsync(command, cancellationToken).ConfigureAwait(false);
            HandlerLog.Completed(logger, "Command", typeof(TCommand).Name, result, Stopwatch.GetElapsedTime(started));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HandlerLog.Failed(logger, ex, "Command", typeof(TCommand).Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }
}

/// <summary>Logs duration and outcome of every query; registered automatically around each handler.</summary>
internal sealed partial class LoggingQueryHandlerDecorator<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    ILogger<LoggingQueryHandlerDecorator<TQuery, TResult>> logger)
    : IQueryHandler<TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    public async Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await inner.HandleAsync(query, cancellationToken).ConfigureAwait(false);
            HandlerLog.Completed(logger, "Query", typeof(TQuery).Name, result, Stopwatch.GetElapsedTime(started));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HandlerLog.Failed(logger, ex, "Query", typeof(TQuery).Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }
}

internal static partial class HandlerLog
{
    public static void Completed<TResult>(ILogger logger, string kind, string name, TResult result, TimeSpan elapsed)
    {
        if (result is Result { Error: { } error })
            Rejected(logger, kind, name, error.Code, error.Message, elapsed.TotalMilliseconds);
        else
            Succeeded(logger, kind, name, elapsed.TotalMilliseconds);
    }

    [LoggerMessage(EventId = 1000, Level = LogLevel.Debug, Message = "{Kind} {Name} completed in {ElapsedMs:F1} ms")]
    private static partial void Succeeded(ILogger logger, string kind, string name, double elapsedMs);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning, Message = "{Kind} {Name} rejected with {ErrorCode}: {ErrorMessage} ({ElapsedMs:F1} ms)")]
    private static partial void Rejected(ILogger logger, string kind, string name, string errorCode, string errorMessage, double elapsedMs);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Error, Message = "{Kind} {Name} failed after {ElapsedMs:F1} ms")]
    public static partial void Failed(ILogger logger, Exception exception, string kind, string name, double elapsedMs);
}