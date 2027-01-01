using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using TaxPlanner.Infrastructure.Persistence;
using TaxPlanner.Infrastructure.Persistence.Migrations;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class PersistenceFoundationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"taxplanner-infra-{Guid.NewGuid():N}");
    private readonly DataStoreOptions _store;
    private readonly SqliteConnectionFactory _factory;

    public PersistenceFoundationTests()
    {
        _store = DataStoreOptions.Create(_dir);
        _factory = new SqliteConnectionFactory(_store);
    }

    private MigrationRunner Runner() => new(_factory, TimeProvider.System, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public async Task Migrate_FreshDatabase_CreatesSchemaAndIsIdempotent()
    {
        Assert.Equal(MigrationRunner.LatestVersion, await Runner().MigrateAsync());
        Assert.Equal(0, await Runner().MigrateAsync());

        await using var c = await _factory.OpenAsync();
        var tables = (await c.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table'")).ToHashSet();
        Assert.Superset(new HashSet<string> { "tax_year_settings", "salary_periods", "rent_periods", "deductions", "tax_payments", "snapshots", "rule_versions", "scenarios", "attachments", "recommendation_statuses", "app_settings", "schema_version" }, tables);
        Assert.Equal(MigrationRunner.LatestVersion, await c.ExecuteScalarAsync<int>("SELECT MAX(version) FROM schema_version"));
    }

    [Fact]
    public async Task Migrate_PreMigrationDatabase_AddsMissingColumnsAndKeepsData()
    {
        // Shape of a database created by an early release: no schema_version, scenarios without lock columns.
        await using (var c = await _factory.OpenAsync())
        {
            await c.ExecuteAsync("""
                CREATE TABLE scenarios (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, tax_year TEXT NOT NULL, name TEXT NOT NULL,
                    basis TEXT NOT NULL DEFAULT 'BaseSalary', hike_percent TEXT NULL, target_amount TEXT NULL,
                    component_mode TEXT NOT NULL DEFAULT 'Proportional', lock_gratuity INTEGER NOT NULL DEFAULT 0,
                    balancing_component TEXT NOT NULL DEFAULT 'Basket', effective_date TEXT NULL,
                    bonus_label TEXT NOT NULL DEFAULT '', bonus_amount TEXT NOT NULL DEFAULT '0',
                    employer_nps_rate_percent TEXT NOT NULL DEFAULT '0', created_at_utc TEXT NOT NULL);
                INSERT INTO scenarios (tax_year, name, created_at_utc) VALUES ('2026-27', 'Legacy', '2026-01-01');
                """);
        }

        await Runner().MigrateAsync();

        await using var conn = await _factory.OpenAsync();
        var columns = (await conn.QueryAsync<string>("SELECT name FROM pragma_table_info('scenarios')")).ToList();
        Assert.Contains("locked_basic", columns);
        Assert.Contains("locked_hra", columns);
        Assert.Contains("locked_employer_pf", columns);
        Assert.Equal("Legacy", await conn.ExecuteScalarAsync<string>("SELECT name FROM scenarios"));
    }

    [Fact]
    public async Task DbSession_CommitsOrRollsBackAndJoinsNestedTransactions()
    {
        await Runner().MigrateAsync();
        const string Insert = "INSERT INTO app_settings (key, value, updated_at_utc) VALUES (@Key, 'v', 'now')";

        await using (var session = new DbSession(_factory))
        {
            await session.ExecuteInTransactionAsync(async ct =>
            {
                await session.ExecuteAsync(Insert, new { Key = "outer" }, ct);
                await session.ExecuteInTransactionAsync(ct2 => session.ExecuteAsync(Insert, new { Key = "nested" }, ct2), ct);
            });

            await Assert.ThrowsAsync<InvalidOperationException>(() => session.ExecuteInTransactionAsync(async ct =>
            {
                await session.ExecuteAsync(Insert, new { Key = "rolled-back" }, ct);
                throw new InvalidOperationException("fail");
            }));
        }

        await using var verify = new DbSession(_factory);
        var keys = await verify.QueryAsync<string>("SELECT key FROM app_settings ORDER BY key");
        Assert.Equal(["nested", "outer"], keys);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }
}