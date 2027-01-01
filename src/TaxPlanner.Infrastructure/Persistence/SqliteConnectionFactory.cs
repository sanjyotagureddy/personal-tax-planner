using Microsoft.Data.Sqlite;

namespace TaxPlanner.Infrastructure.Persistence;

public sealed class SqliteConnectionFactory(DataStoreOptions options)
{
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(options.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}