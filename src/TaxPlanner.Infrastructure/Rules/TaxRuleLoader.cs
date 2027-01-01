using TaxPlanner.Infrastructure.Persistence;
using System.Text.Json;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Rules;

public static class TaxRuleLoader
{
    public static TaxRuleProfile LoadFromFile(string path) => LoadFromJson(File.ReadAllText(path));

    public static TaxRuleProfile LoadFromJson(string json) =>
        JsonSerializer.Deserialize<TaxRuleProfile>(json, StorageJson.Options)
            ?? throw new InvalidOperationException("Failed to deserialize tax rule profile JSON.");

    public static IReadOnlyList<TaxRuleProfile> LoadAllFromDirectory(string rulesDirectory)
    {
        if (!Directory.Exists(rulesDirectory))
            return [];

        return [.. Directory.EnumerateFiles(rulesDirectory, "*.json")
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(LoadFromFile)];
    }
}