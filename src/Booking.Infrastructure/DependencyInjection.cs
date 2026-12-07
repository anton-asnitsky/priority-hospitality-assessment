using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Infrastructure;

/// <summary>Registers infrastructure adapters behind the application ports (ADR 0003).</summary>
public static class DependencyInjection
{
    /// <summary>Runtime connection string, as role <c>booking_app</c> (DML only, ADR 0018).</summary>
    public const string BookingDbConnectionName = "BookingDb";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddDbContext<BookingDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(BookingDbConnectionName)
                ?? throw new InvalidOperationException(
                    $"Connection string '{BookingDbConnectionName}' is not configured (ConnectionStrings__{BookingDbConnectionName}).");
            options.UseNpgsql(connectionString);
        });

        // Repositories and the pricing provider land here with F-12 / F-13.
        return services;
    }
}
