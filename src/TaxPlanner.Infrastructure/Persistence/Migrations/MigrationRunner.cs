using System.Reflection;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace TaxPlanner.Infrastructure.Persistence.Migrations;

/// <summary>
/// Applies ordered, idempotent schema migrations and records them in <c>schema_version</c>.
/// Databases created before migrations existed are upgraded safely because every step tolerates existing objects.
/// </summary>
public sealed partial class MigrationRunner(SqliteConnectionFactory connectionFactory, TimeProvider clock, ILogger<MigrationRunner> logger)
{
    private static readonly Migration[] Migrations =
    [
        new(1, "InitialSchema", SqlScript("001_InitialSchema.sql")),
        new(2, "ScenarioLockColumns", async (connection, transaction) =>
        {
            await EnsureColumnAsync(connection, transaction, "scenarios", "locked_basic", "TEXT NULL").ConfigureAwait(false);
            await EnsureColumnAsync(connection, transaction, "scenarios", "locked_hra", "TEXT NULL").ConfigureAwait(false);
            await EnsureColumnAsync(connection, transaction, "scenarios", "locked_employer_pf", "TEXT NULL").ConfigureAwait(false);
        }),
        new(3, "AppSettings", SqlScript("003_AppSettings.sql")),
        new(4, "TaxYearIndexes", SqlScript("004_TaxYearIndexes.sql")),
        new(5, "SalaryComponents", SqlScript("005_SalaryComponents.sql")),
        new(6, "TaxYearBonus", (connection, transaction) =>
            EnsureColumnAsync(connection, transaction, "tax_year_settings", "bonus_amount", "TEXT NOT NULL DEFAULT '0'")),
        new(7, "IncomeSources", SqlScript("007_IncomeSources.sql")),
        new(8, "TaxpayerProfile", SqlScript("008_TaxpayerProfile.sql")),
        new(9, "HouseProperty", (connection, transaction) =>
            EnsureColumnAsync(connection, transaction, "other_income_entries", "house_property_json", "TEXT NULL")),
    ];

    public static int LatestVersion => Migrations[^1].Version;

    /// <returns>Number of migrations applied.</returns>
    public async Task<int> MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("PRAGMA journal_mode = WAL;").ConfigureAwait(false);
        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS schema_version (
                version INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                applied_at_utc TEXT NOT NULL
            );
            """).ConfigureAwait(false);

        var current = await connection.ExecuteScalarAsync<long?>("SELECT MAX(version) FROM schema_version;").ConfigureAwait(false) ?? 0;
        var applied = 0;
        foreach (var migration in Migrations.Where(m => m.Version > current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await migration.Apply(connection, transaction).ConfigureAwait(false);
            await connection.ExecuteAsync(
                "INSERT INTO schema_version (version, name, applied_at_utc) VALUES (@Version, @Name, @Now);",
                new { migration.Version, migration.Name, Now = StorageFormat.Timestamp(clock) },
                transaction).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            LogApplied(logger, migration.Version, migration.Name);
            applied++;
        }

        return applied;
    }

    private static Func<SqliteConnection, SqliteTransaction, Task> SqlScript(string resourceName) =>
        async (connection, transaction) =>
        {
            await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Migrations.{resourceName}")
                ?? throw new InvalidOperationException($"Embedded migration script '{resourceName}' not found.");
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync().ConfigureAwait(false);
            await connection.ExecuteAsync(sql, transaction: transaction).ConfigureAwait(false);
        };

    private static async Task EnsureColumnAsync(SqliteConnection connection, SqliteTransaction transaction, string table, string column, string definition)
    {
        var columns = await connection.QueryAsync<string>($"SELECT name FROM pragma_table_info('{table}');", transaction: transaction).ConfigureAwait(false);
        if (!columns.Contains(column, StringComparer.OrdinalIgnoreCase))
            await connection.ExecuteAsync($"ALTER TABLE {table} ADD COLUMN {column} {definition};", transaction: transaction).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 2000, Level = LogLevel.Information, Message = "Applied database migration {Version} ({Name})")]
    private static partial void LogApplied(ILogger logger, int version, string name);

    private sealed record Migration(int Version, string Name, Func<SqliteConnection, SqliteTransaction, Task> Apply);
}