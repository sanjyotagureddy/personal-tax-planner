using Microsoft.Data.Sqlite;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>Location of the local, private data store (SQLite database + attachment files).</summary>
public sealed record DataStoreOptions(string DataDirectory)
{
    public string DatabasePath => Path.Combine(DataDirectory, "taxplanner.db");

    public string AttachmentsDirectory => Path.Combine(DataDirectory, "attachments");

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        ForeignKeys = true,
        Pooling = true,
    }.ToString();

    public static DataStoreOptions Create(string dataDirectory)
    {
        var options = new DataStoreOptions(Path.GetFullPath(dataDirectory));
        Directory.CreateDirectory(options.DataDirectory);
        Directory.CreateDirectory(options.AttachmentsDirectory);
        return options;
    }
}