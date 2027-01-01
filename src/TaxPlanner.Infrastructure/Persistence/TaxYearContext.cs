using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain.Common;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>Active tax year: the stored <c>active_tax_year</c> setting, otherwise the latest year with tax rules.</summary>
internal sealed class TaxYearContext(IAppSettingsRepository appSettings, IRuleCatalog ruleCatalog) : ITaxYearContext
{
    public const string SettingKey = "active_tax_year";
    private TaxYear? _cached;

    public async ValueTask<TaxYear> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_cached is { } cached)
            return cached;

        var stored = await appSettings.GetAsync(SettingKey, cancellationToken).ConfigureAwait(false);
        _cached = TaxYear.TryParse(stored, out var parsed) ? parsed : LatestRuleYear(ruleCatalog);
        return _cached.Value;
    }

    public static TaxYear LatestRuleYear(IRuleCatalog ruleCatalog) =>
        ruleCatalog.LoadAll()
            .Select(r => TaxYear.TryParse(r.TaxYear, out var y) ? y : (TaxYear?)null)
            .Where(y => y.HasValue)
            .Select(y => y!.Value)
            .DefaultIfEmpty(TaxYear.Containing(DateOnly.FromDateTime(DateTime.UtcNow)))
            .Max();
}