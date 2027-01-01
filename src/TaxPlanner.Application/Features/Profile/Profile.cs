using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Application.Features.Profile;

public sealed record GetTaxpayerProfileQuery : IQuery<TaxpayerProfile>;

public sealed class GetTaxpayerProfileHandler(ITaxpayerProfileRepository repo)
    : IQueryHandler<GetTaxpayerProfileQuery, TaxpayerProfile>
{
    public Task<TaxpayerProfile> HandleAsync(GetTaxpayerProfileQuery query, CancellationToken cancellationToken = default) =>
        repo.GetAsync(cancellationToken);
}

public sealed record UpdateTaxpayerProfileCommand(TaxpayerProfile Profile) : ICommand;

public sealed class UpdateTaxpayerProfileHandler(ITaxpayerProfileRepository repo)
    : ICommandHandler<UpdateTaxpayerProfileCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateTaxpayerProfileCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await repo.SaveAsync(command.Profile, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}
