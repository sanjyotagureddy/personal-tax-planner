namespace TaxPlanner.Application.Abstractions;

/// <summary>A request that changes state and returns <typeparamref name="TResult"/>.</summary>
#pragma warning disable CA1040 // Marker interfaces are intentional: they let handlers be discovered and typed.
public interface ICommand<TResult>;

/// <summary>A state-changing request whose only outcome is success or an <see cref="Error"/>.</summary>
public interface ICommand : ICommand<Result>;

/// <summary>A read-only request returning <typeparamref name="TResult"/>.</summary>
public interface IQuery<TResult>;
#pragma warning restore CA1040

public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken = default);
}

public interface IQueryHandler<in TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken = default);
}