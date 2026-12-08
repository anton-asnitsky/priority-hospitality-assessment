using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Messaging;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Realtime;

/// <summary>
/// F-66 wiring (frontend.md section 6, events/README.md section 5). Two sources feed one <see cref="IBookingChangeNotifier"/>:
/// <list type="bullet">
/// <item>Messaging on (<c>RabbitMq:Host</c>): booking-api consumes its own events from the single competing-consumer
/// queue <c>booking.realtime-push</c>, so a push follows the committed outbox row, exactly as other consumers see it.</item>
/// <item>Messaging off (the core stack): the save that commits the change pushes it in-process right after the commit
/// (<see cref="Auditing.AuditInterceptor"/>), so the mandatory stack needs no broker for real-time updates.</item>
/// </list>
/// </summary>
public static class RealtimePushSetup
{
    public const string Consumer = "booking";
    public const string Queue = "booking.realtime-push";

    /// <summary>One queue, bound to the three booking events (<c>asyncapi.yaml</c>, consumer <c>booking</c>).</summary>
    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new(Queue, BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new(Queue, BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new(Queue, BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
    ];

    public static ConsumerTopology Topology(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);

    /// <summary>
    /// Registers the consumer of <c>booking.realtime-push</c> when messaging is on. The notifier itself is the API's
    /// (SignalR); without one (tools, tests) nothing is pushed.
    /// </summary>
    public static IServiceCollection AddRealtimePush(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!MessagingSetup.UsesMessaging(configuration))
        {
            return services;
        }

        services.AddOptions<ConsumerOptions>().Bind(configuration.GetSection(ConsumerOptions.SectionName));
        services.AddSingleton(_ => Topology());
        services.AddSingleton<ConsumerHostStatus>();
        services.AddScoped<IMessageHandler, RealtimePushHandler>();
        services.AddHostedService<RabbitMqConsumerHost>();
        return services;
    }
}

/// <summary>Turns the domain events of one save into the changes the push carries (messaging off).</summary>
public static class BookingChanges
{
    public static IReadOnlyList<BookingChange> From(IReadOnlyList<PendingEvents> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        var changes = new List<BookingChange>();
        foreach (var (aggregate, events) in pending)
        {
            if (aggregate is not BookingEntity booking || events.Count == 0)
            {
                continue;
            }

            // One push per booking per save: the last event's version, and the status the booking has now.
            changes.Add(new BookingChange(booking.Id, booking.GuestId, booking.HotelId, booking.Status.ToString(), events[^1].StreamVersion));
        }

        return changes;
    }
}

/// <summary>
/// <c>booking.realtime-push</c> delivery -> push (messaging on). A malformed or foreign envelope is permanent and goes
/// to the dead-letter queue; a push that throws is retried by the consumer host like any other handler.
/// </summary>
internal sealed partial class RealtimePushHandler(IBookingChangeNotifier? notifier, ILogger<RealtimePushHandler> logger) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var change = RealtimeEventReader.Read(message.Body);
        if (notifier is not null)
        {
            await notifier.NotifyAsync([change], cancellationToken);
        }

        LogPushed(logger, change.BookingId, change.Version);
    }

    [LoggerMessage(EventId = 6601, Level = LogLevel.Debug, Message = "Pushed booking {BookingId} at version {Version}")]
    private static partial void LogPushed(ILogger logger, Guid bookingId, int version);
}

/// <summary>Envelope v1 of a booking event -> <see cref="BookingChange"/>; anything else is a permanent failure.</summary>
public static class RealtimeEventReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    public static BookingChange Read(ReadOnlyMemory<byte> body)
    {
        EventEnvelope envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EventEnvelope>(body.Span, Json) ?? throw new JsonException("Empty envelope.");
        }
        catch (JsonException ex)
        {
            throw new PermanentMessageException("schema_invalid", "The envelope is not valid JSON of envelope v1.", ex);
        }

        if (envelope.Producer != BookingEvents.Producer || envelope.Version != 1 || envelope.StreamVersion < 1
            || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            throw new PermanentMessageException("schema_invalid", "The envelope is not a booking event of version 1.");
        }

        try
        {
            var (bookingId, guestId, hotelId, status) = envelope.EventType switch
            {
                BookingEvents.Created => Ids(envelope.Data.Deserialize<BookingCreatedV1>(Json), BookingStatus.Confirmed),
                // Only a Confirmed booking can change (F-14), so it still is one.
                BookingEvents.DatesChanged => Ids(envelope.Data.Deserialize<BookingDatesChangedV1>(Json), BookingStatus.Confirmed),
                BookingEvents.Cancelled => Ids(envelope.Data.Deserialize<BookingCancelledV1>(Json), BookingStatus.Cancelled),
                _ => throw new PermanentMessageException("unknown_event_type", "This consumer does not handle the event type."),
            };
            if (bookingId == Guid.Empty || guestId == Guid.Empty || hotelId < 1)
            {
                throw new PermanentMessageException("schema_invalid", "Booking, guest or hotel id is missing.");
            }

            return new BookingChange(bookingId, guestId, hotelId, status.ToString(), envelope.StreamVersion);
        }
        catch (JsonException ex)
        {
            throw new PermanentMessageException("schema_invalid", "The event data does not match its schema.", ex);
        }
    }

    private static (Guid, Guid, int, BookingStatus) Ids(BookingCreatedV1? data, BookingStatus status) =>
        data is null ? throw new JsonException("Empty data.") : (data.BookingId, data.GuestId, data.HotelId, status);

    private static (Guid, Guid, int, BookingStatus) Ids(BookingDatesChangedV1? data, BookingStatus status) =>
        data is null ? throw new JsonException("Empty data.") : (data.BookingId, data.GuestId, data.HotelId, status);

    private static (Guid, Guid, int, BookingStatus) Ids(BookingCancelledV1? data, BookingStatus status) =>
        data is null ? throw new JsonException("Empty data.") : (data.BookingId, data.GuestId, data.HotelId, status);
}

/// <summary>Readiness: Degraded while the push consumer is not consuming; bookings and the API are unaffected (P5).</summary>
public sealed class RealtimeConsumerHealthCheck(ConsumerHostStatus status) : IHealthCheck
{
    public const string Name = "realtime-push";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(status.Consuming
            ? HealthCheckResult.Healthy("Consuming booking.realtime-push.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not consuming ({status.LastError ?? "starting"})."));
    }
}
