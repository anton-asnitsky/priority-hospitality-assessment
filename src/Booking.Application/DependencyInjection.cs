using System.Reflection;
using Booking.Application.Abstractions;
using Booking.Application.Validation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Booking.Application;

/// <summary>Registers application-layer services: command/query handlers and validators (ADR 0003).</summary>
public static class DependencyInjection
{
    private const string UndecoratedKey = "undecorated-handler";

    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatorsFromAssembly(typeof(AssemblyReference).Assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        return services.AddHandlersFrom(typeof(AssemblyReference).Assembly);
    }

    /// <summary>
    /// Registers every concrete <see cref="ICommandHandler{TCommand, TResult}"/> and
    /// <see cref="IQueryHandler{TQuery, TResult}"/> of <paramref name="assembly"/>, wrapped in the validation
    /// decorator, so a handler never runs on a request that failed validation (F-17).
    /// </summary>
    public static IServiceCollection AddHandlersFrom(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assembly);

        // Open generic types (the decorators themselves) are skipped.
        var handlers = assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false });
        foreach (var handler in handlers)
        {
            foreach (var contract in handler.GetInterfaces().Where(i => i.IsGenericType))
            {
                var definition = contract.GetGenericTypeDefinition();
                var decorator = definition == typeof(ICommandHandler<,>) ? typeof(ValidatingCommandHandler<,>)
                    : definition == typeof(IQueryHandler<,>) ? typeof(ValidatingQueryHandler<,>)
                    : null;
                if (decorator is null)
                {
                    continue;
                }

                // The concrete handler is only a keyed service, so nothing can resolve it around the decorator.
                services.TryAddKeyedScoped(handler, UndecoratedKey);
                var decoratorType = decorator.MakeGenericType(contract.GetGenericArguments());
                services.AddScoped(contract, provider =>
                    ActivatorUtilities.CreateInstance(provider, decoratorType, provider.GetRequiredKeyedService(handler, UndecoratedKey)));
            }
        }

        return services;
    }
}
