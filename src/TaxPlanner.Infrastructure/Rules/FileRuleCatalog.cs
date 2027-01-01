using System.Text.Json;
using TaxPlanner.Application;
using TaxPlanner.Domain;
using TaxPlanner.Infrastructure.Persistence;

namespace TaxPlanner.Infrastructure.Rules;

/// <summary>Infrastructure adapter loading and creating versioned tax rule JSON files from disk.</summary>
public sealed class FileRuleCatalog(string rulesDirectory) : IRuleCatalog
{
    private readonly Lock _gate = new();
    private IReadOnlyList<TaxRuleProfile> _rules = TaxRuleLoader.LoadAllFromDirectory(rulesDirectory);

    public IReadOnlyList<TaxRuleProfile> LoadAll()
    {
        lock (_gate)
            return _rules;
    }

    public TaxRuleProfile GetActiveRule(string taxYear, string? preferredVersionId = null)
    {
        IReadOnlyList<TaxRuleProfile> snapshot;
        lock (_gate)
            snapshot = _rules;

        if (!string.IsNullOrWhiteSpace(preferredVersionId))
        {
            var match = snapshot.FirstOrDefault(r => string.Equals(r.VersionId, preferredVersionId, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return snapshot.FirstOrDefault(r => r.TaxYear == taxYear)
            ?? throw new InvalidOperationException($"No rule profile found for tax year '{taxYear}' in '{rulesDirectory}'.");
    }

    public async Task<TaxRuleProfile> SaveNewRuleAsync(TaxRuleProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Directory.CreateDirectory(rulesDirectory);

        var filePath = Path.Combine(rulesDirectory, $"ty-{profile.TaxYear}.json");
        if (File.Exists(filePath))
            throw new InvalidOperationException($"Rule file '{Path.GetFileName(filePath)}' already exists.");

        var json = JsonSerializer.Serialize(profile, StorageJson.Options);
        var tempPath = filePath + ".tmp";
        await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, filePath);

        lock (_gate)
            _rules = TaxRuleLoader.LoadAllFromDirectory(rulesDirectory);

        return profile;
    }
}
