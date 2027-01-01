using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Common;

namespace TaxPlanner.Application;

public static class DependencyInjection
{
    /// <summary>Registers every command/query handler in this assembly (scoped, wrapped in a logging decorator) and the system clock.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<WorkspaceEvaluator>();
        services.AddHandlersFrom(typeof(DependencyInjection).Assembly);
        return services;
    }

    internal static IServiceCollection AddHandlersFrom(this IServiceCollection services, Assembly assembly)
    {
        var handlerTypes = assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false });

        foreach (var handlerType in handlerTypes)
        {
            foreach (var contract in handlerType.GetInterfaces().Where(i => i.IsGenericType))
            {
                var definition = contract.GetGenericTypeDefinition();
                var decorator = definition == typeof(ICommandHandler<,>) ? typeof(LoggingCommandHandlerDecorator<,>)
                    : definition == typeof(IQueryHandler<,>) ? typeof(LoggingQueryHandlerDecorator<,>)
                    : null;
                if (decorator is null)
                    continue;

                services.TryAddScoped(handlerType);
                var closedDecorator = decorator.MakeGenericType(contract.GetGenericArguments());
                services.AddScoped(contract, sp => ActivatorUtilities.CreateInstance(sp, closedDecorator, sp.GetRequiredService(handlerType)));
            }
        }

        return services;
    }
}