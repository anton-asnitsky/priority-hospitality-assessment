using System.Text;
using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Notification.Worker.Application;
using Notification.Worker.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace Notification.IntegrationTests;

/// <summary>
/// The worker on the fixture's containers. booking-api is replaced by <see cref="FakeContacts"/> (the Kiota client has
/// its own tests); delay tiers keep their names but last one second, so retries finish within a test.
/// </summary>
public sealed class WorkerFactory(NotificationFixture fixture) : WebApplicationFactory<Program>
{
    public static readonly IReadOnlyList<DelayTier> FastTiers =
        [new("10s", TimeSpan.FromSeconds(1)), new("1m", TimeSpan.FromSeconds(1)), new("5m", TimeSpan.FromSeconds(1))];

    public FakeContacts Contacts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("ConnectionStrings:NotificationDb", fixture.AppConnectionString);
        builder.UseSetting("RabbitMq:Host", fixture.BrokerHost);
        builder.UseSetting("RabbitMq:Port", fixture.BrokerPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMq:Username", "notification");
        builder.UseSetting("RabbitMq:Password", NotificationFixture.NotificationBrokerPassword);
        builder.UseSetting("Smtp:Host", fixture.SmtpHost);
        builder.UseSetting("Smtp:Port", fixture.SmtpPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("BookingApi:ClientSecret", "test-only-secret");
        builder.UseSetting("Consumer:InProcessBackoff", "00:00:00.020");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IGuestContactClient>(Contacts);
            services.AddSingleton(_ => NotificationTopology.Create(FastTiers));
        });
    }

    /// <summary>Starts the host and waits until it consumes, so published messages find their queues.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _ = Services;
        var status = Services.GetRequiredService<ConsumerHostStatus>();
        for (var i = 0; i < 200 && !status.Consuming; i++)
        {
            await Task.Delay(100, cancellationToken);
        }

        status.Consuming.ShouldBeTrue($"the worker did not start consuming ({status.LastError})");
    }

    /// <summary>Publishes as booking-api does: the booking user, booking.events, message-id = eventId.</summary>
    public async Task PublishAsync(string routingKey, byte[] body, Guid eventId, CancellationToken cancellationToken)
    {
        await using var connection = await fixture.ConnectAsync("booking", NotificationFixture.BookingPassword, cancellationToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        var properties = new BasicProperties
        {
            MessageId = eventId.ToString(),
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            CorrelationId = "it-correlation",
            Headers = new Dictionary<string, object?> { [MessageHeaders.CorrelationId] = "it-correlation" },
        };
        await channel.BasicPublishAsync(BookingEvents.Exchange, routingKey, mandatory: true, properties, body, cancellationToken);
    }

    public static byte[] Envelope(string eventType, object data, Guid eventId, string? streamId = null) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new EventEnvelope(eventId, eventType, 1, DateTimeOffset.UtcNow, "it-correlation", null, BookingEvents.Producer,
                streamId ?? $"booking-{Guid.CreateVersion7()}", 1, JsonSerializer.SerializeToElement(data, data.GetType(), JsonSerializerOptions.Web)),
            JsonSerializerOptions.Web));
}

/// <summary>booking-api's contact endpoint: known guests, unknown guests, and guests whose lookup fails N times.</summary>
public sealed class FakeContacts : IGuestContactClient
{
    private readonly Dictionary<Guid, GuestContact> _contacts = [];
    private readonly Dictionary<Guid, int> _failuresLeft = [];
    private readonly Dictionary<Guid, int> _calls = [];
    private readonly Lock _gate = new();

    public void Add(Guid guestId, GuestContact contact, int failures = 0)
    {
        lock (_gate)
        {
            _contacts[guestId] = contact;
            _failuresLeft[guestId] = failures;
        }
    }

    public int Calls(Guid guestId)
    {
        lock (_gate)
        {
            return _calls.GetValueOrDefault(guestId);
        }
    }

    public Task<GuestContact?> FindAsync(Guid guestId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls[guestId] = _calls.GetValueOrDefault(guestId) + 1;
            if (_failuresLeft.GetValueOrDefault(guestId) > 0)
            {
                _failuresLeft[guestId]--;
                throw new HttpRequestException("booking-api unavailable (test)");
            }

            return Task.FromResult(_contacts.GetValueOrDefault(guestId));
        }
    }
}
