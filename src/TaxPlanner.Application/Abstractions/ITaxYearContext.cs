using TaxPlanner.Domain.Common;

namespace TaxPlanner.Application.Abstractions;

/// <summary>Provides the tax year the user is currently working in.</summary>
public interface ITaxYearContext
{
    ValueTask<TaxYear> GetCurrentAsync(CancellationToken cancellationToken = default);
}