using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>JSON settings shared by rule files, local seed files, backups and stored rule payloads.</summary>
internal static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new StorageCodes.JsonConverterFactory(), new JsonStringEnumConverter() }
    };
}