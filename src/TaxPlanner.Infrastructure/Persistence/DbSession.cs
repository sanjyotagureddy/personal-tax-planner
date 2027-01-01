using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using TaxPlanner.Application.Abstractions;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>
/// One SQLite connection per DI scope (request). Repositories run their commands through this session so that
/// work wrapped in <see cref="ExecuteInTransactionAsync{T}"/> shares a single transaction.
/// </summary>
public sealed class DbSession(SqliteConnectionFactory connectionFactory) : IUnitOfWork, IAsyncDisposable, IDisposable
{
    // Map snake_case columns (tax_year) onto PascalCase row properties (TaxYear).
    private static readonly bool DapperConfigured = ConfigureDapper();

    private SqliteConnection? _connection;
    private SqliteTransaction? _transaction;

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_transaction is not null)
            return await work(cancellationToken).ConfigureAwait(false);

        var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        _transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await work(cancellationToken).ConfigureAwait(false);
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }
    }

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        return ExecuteInTransactionAsync(async ct =>
        {
            await work(ct).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parameters = null, CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<T>(Command(sql, parameters, cancellationToken)).ConfigureAwait(false);
        return rows.AsList();
    }

    public async Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? parameters = null, CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<T>(Command(sql, parameters, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteAsync(string sql, object? parameters = null, CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteAsync(Command(sql, parameters, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<T?> ExecuteScalarAsync<T>(string sql, object? parameters = null, CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<T>(Command(sql, parameters, cancellationToken)).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }

    private async Task<SqliteConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { State: ConnectionState.Open })
            return _connection;

        _connection = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
        return _connection;
    }

    private CommandDefinition Command(string sql, object? parameters, CancellationToken cancellationToken) =>
        DapperConfigured ? new(sql, parameters, _transaction, cancellationToken: cancellationToken) : default;

    private static bool ConfigureDapper()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        return true;
    }
}