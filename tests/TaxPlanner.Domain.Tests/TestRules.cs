using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Domain.Tests;

/// <summary>Loads rule JSON copied into the test output, independent of the Storage layer.</summary>
internal static class TestRules
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static TaxRuleProfile Load(string fileName = "ty-2026-27.json") =>
        JsonSerializer.Deserialize<TaxRuleProfile>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules", fileName)), Options)!;
}