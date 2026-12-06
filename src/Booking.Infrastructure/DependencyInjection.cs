using Microsoft.Extensions.DependencyInjection;

namespace Booking.Infrastructure;

/// <summary>Registers infrastructure adapters behind the application ports (ADR 0003).</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // EF Core + Npgsql (F-10), repositories and the pricing provider land here from M1.
        return services;
    }
}
