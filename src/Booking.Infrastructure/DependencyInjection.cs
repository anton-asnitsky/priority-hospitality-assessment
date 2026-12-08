using Booking.Application.Abstractions;
using Booking.Application.Audit;
using Booking.Application.Bookings;
using Booking.Application.Guests;
using Booking.Application.Hotels;
using Booking.Application.Preferences;
using Booking.Application.Rooms;
using Booking.Application.Security;
using Booking.Infrastructure.Auditing;
using Booking.Infrastructure.Bookings;
using Booking.Infrastructure.Caching;
using Booking.Infrastructure.Guests;
using Booking.Infrastructure.Idempotency;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.Preferences;
using Booking.Infrastructure.Pricing;
using Booking.Infrastructure.Realtime;
using Booking.Infrastructure.Rooms;
using Booking.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Booking.Infrastructure;

/// <summary>Registers infrastructure adapters behind the application ports (ADR 0003).</summary>
public static class DependencyInjection
{
    /// <summary>Runtime connection string, as role <c>booking_app</c> (DML only, ADR 0018).</summary>
    public const string BookingDbConnectionName = "BookingDb";

    /// <summary>IANA time zone of Hotel 1 (D-09); compose sets it from <c>HOTEL_TIME_ZONE</c>.</summary>
    public const string HotelTimeZoneKey = "Hotel:TimeZone";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The audit interceptor reads the acting user; the API registers ICurrentUser (none in tools and tests).
        // F-52: with messaging on, the interceptor also writes the outbox rows (OutboxWriter is registered then only).
        // F-66: without messaging the interceptor pushes committed changes in-process; with it, the realtime-push
        // consumer does (AddRealtimePush), so the interceptor gets no notifier and nothing is pushed twice.
        services.AddScoped(provider =>
        {
            var outbox = provider.GetService<OutboxWriter>();
            return new AuditInterceptor(
                provider.GetService<ICurrentUser>(),
                provider.GetService<ICorrelationContext>(),
                outbox,
                outbox is null ? provider.GetService<IBookingChangeNotifier>() : null);
        });
        services.AddDbContext<BookingDbContext>((provider, options) =>
        {
            var connectionString = configuration.GetConnectionString(BookingDbConnectionName)
                ?? throw new InvalidOperationException(
                    $"Connection string '{BookingDbConnectionName}' is not configured (ConnectionStrings__{BookingDbConnectionName}).");
            options.UseNpgsql(connectionString).AddInterceptors(provider.GetRequiredService<AuditInterceptor>());
        });

        services.TryAddSingleton(TimeProvider.System);
        // F-72: the hotel catalogue in memory, and each hotel's own "today" from its zone.
        services.AddSingleton<Hotels.HotelDirectory>();
        services.AddSingleton<IHotelDirectory>(provider => provider.GetRequiredService<Hotels.HotelDirectory>());
        services.AddSingleton<IHotelClock>(provider =>
        {
            // Resolved once; Program resolves it at start-up so an unknown zone (or missing tzdata) fails fast.
            var zoneId = configuration[HotelTimeZoneKey];
            if (string.IsNullOrWhiteSpace(zoneId))
            {
                throw new InvalidOperationException($"'{HotelTimeZoneKey}' is not configured (Hotel__TimeZone), e.g. Asia/Jerusalem.");
            }

            return new HotelClock(
                provider.GetRequiredService<TimeProvider>(), TimeZoneInfo.FindSystemTimeZoneById(zoneId), provider.GetRequiredService<Hotels.HotelDirectory>());
        });
        services.AddSingleton<IPersistenceErrorTranslator, PersistenceErrorTranslator>();

        services.AddScoped<IAvailabilityQuery, AvailabilityQuery>();
        services.AddAvailabilityCache(configuration);
        services.AddOutboxMessaging(configuration);
        services.AddRealtimePush(configuration);
        services.AddScoped<IGuestBookingsQuery, GuestBookingsQuery>();
        services.AddScoped<IGuestContactQuery, GuestContactQuery>();
        services.AddScoped<IGuestExportQuery, GuestExportQuery>();
        services.AddScoped<IGuestRepository, GuestStore>();
        services.AddSingleton<IErasedGuests, ErasedGuestsRegistry>();
        services.AddScoped<IGuestPreferencesQuery, GuestPreferencesQuery>();
        services.AddScoped<IGuestPreferencesRepository, GuestPreferencesStore>();
        services.AddScoped<IRoomInventoryQuery, RoomInventoryQuery>();
        services.AddScoped<IAuditLogQuery, AuditLogQuery>();
        services.AddPricing(configuration);

        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddHostedService<IdempotencyKeyCleanup>();

        services.AddScoped<BookingStore>();
        services.AddScoped<IBookingRepository>(provider => provider.GetRequiredService<BookingStore>());
        services.AddScoped<IReferenceData>(provider => provider.GetRequiredService<BookingStore>());
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<BookingStore>());
        return services;
    }
}
