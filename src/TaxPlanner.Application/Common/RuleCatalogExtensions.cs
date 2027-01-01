using TaxPlanner.Domain;

namespace TaxPlanner.Application.Common;

public static class RuleCatalogExtensions
{
    /// <summary>Rule version for a tax year, falling back to the latest known rules when the year has no dedicated profile.</summary>
    public static string DefaultVersionIdFor(this IRuleCatalog catalog, string taxYear)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var rules = catalog.LoadAll();
        return (rules.FirstOrDefault(r => r.TaxYear == taxYear)
                ?? rules.OrderByDescending(r => r.TaxYear, StringComparer.Ordinal).FirstOrDefault()
                ?? throw new InvalidOperationException("No tax rule profiles are configured."))
            .VersionId;
    }
}