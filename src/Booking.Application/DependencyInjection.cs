using Microsoft.Extensions.DependencyInjection;

namespace Booking.Application;

/// <summary>Registers application-layer services: command/query handlers and validators (ADR 0003).</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Handlers (ICommandHandler / IQueryHandler, no MediatR - D-02) and validators land here from M1.
        return services;
    }
}
