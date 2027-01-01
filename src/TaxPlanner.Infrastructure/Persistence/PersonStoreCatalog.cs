using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using TaxPlanner.Infrastructure.Persistence.Migrations;

namespace TaxPlanner.Infrastructure.Persistence;

public sealed record PersonStore(string Id, string Name);

/// <summary>Local person catalog; the default person retains the original data directory.</summary>
public sealed class PersonStoreCatalog(DataStoreOptions root) : IDisposable
{
    public const string DefaultPersonId = "default";
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private readonly HashSet<string> _initialized = [];

    public async Task InitializeAsync(PersonStore person, TimeProvider clock, ILogger<MigrationRunner> logger,
        CancellationToken cancellationToken = default)
    {
        await _initializationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized.Contains(person.Id)) return;
            var factory = new SqliteConnectionFactory(GetStore(person));
            await new MigrationRunner(factory, clock, logger).MigrateAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = await factory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("""
                INSERT INTO taxpayer_profile (id, display_name) VALUES (1, @Name) ON CONFLICT(id) DO NOTHING
                """, person).ConfigureAwait(false);
            _initialized.Add(person.Id);
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    public void Dispose() => _initializationGate.Dispose();

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root.DataDirectory, "people.db"),
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("""
                CREATE TABLE IF NOT EXISTS people (id TEXT PRIMARY KEY, name TEXT NOT NULL);
                INSERT INTO people (id, name) VALUES ('default', 'Primary Profile') ON CONFLICT(id) DO NOTHING;
                """).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<List<PersonStore>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return (await connection.QueryAsync<PersonStore>(
            "SELECT id, name FROM people ORDER BY CASE WHEN id = 'default' THEN 0 ELSE 1 END, name, id")
            .ConfigureAwait(false)).AsList();
    }

    public async Task<PersonStore?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<PersonStore>(
            "SELECT id, name FROM people WHERE id = @id", new { id }).ConfigureAwait(false);
    }

    public async Task<PersonStore> AddAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            throw new ArgumentException("Enter a person name of 1 to 100 characters.", nameof(name));
        var person = new PersonStore(Guid.NewGuid().ToString("N"), name.Trim());
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("INSERT INTO people (id, name) VALUES (@Id, @Name)", person).ConfigureAwait(false);
        return person;
    }

    public async Task RenameAsync(string id, string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            throw new ArgumentException("Enter a person name of 1 to 100 characters.", nameof(name));
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        if (await connection.ExecuteAsync("UPDATE people SET name = @name WHERE id = @id",
            new { id, name = name.Trim() }).ConfigureAwait(false) != 1)
            throw new InvalidOperationException("Person not found.");
    }

    public DataStoreOptions GetStore(PersonStore person)
    {
        if (person.Id == DefaultPersonId)
            return root;
        if (!Guid.TryParseExact(person.Id, "N", out _))
            throw new InvalidOperationException("Invalid person identifier.");
        return DataStoreOptions.Create(Path.Combine(root.DataDirectory, "people", person.Id));
    }
}
