using System.Globalization;
using System.Net;
using System.Text;
using Booking.Api.Realtime;
using Booking.Infrastructure.Realtime;
using Booking.IntegrationTests.Auth;
using Booking.IntegrationTests.Messaging;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using RabbitMQ.Client;

namespace Booking.IntegrationTests.Realtime;

/// <summary>
/// F-66 with messaging on (full mode): booking-api pushes from its own <c>booking.realtime-push</c> queue, after the
/// outbox published the event, and not also in process. The booking broker user owns only that queue's objects (T-38).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class RealtimePushMessagingTests(PostgresFixture database, RabbitMqFixture broker) : IClassFixture<RabbitMqFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Pushes_come_from_the_realtime_queue_once_per_change()
    {
        using var api = new MessagingHubApiFactory(database, broker);
        await using var guest1 = await HubClient.ConnectAsync(api, await BookingsHubTests.TokenAsync(api, "guest1"));
        using var client = await api.CreateClientAsAsync("guest1");

        var id = await BookingsHubTests.BookAsync(client, 5, D(160), D(162));
        (await guest1.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Confirmed", 1));
        using (var cancelled = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await guest1.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Cancelled", 2));

        // No second, in-process push of the same change.
        await Task.Delay(1000, Ct);
        guest1.Received.ShouldNotContain(m => m.BookingId == id);

        // The queue was declared by booking-api itself, bound to the three booking events.
        await using var admin = await broker.ConnectAsAdminAsync(Ct);
        await using var channel = await admin.CreateChannelAsync(cancellationToken: Ct);
        (await channel.QueueDeclarePassiveAsync(RealtimePushSetup.Queue, Ct)).ConsumerCount.ShouldBe(1u);
    }

    [Fact]
    public async Task A_malformed_message_goes_to_the_dead_letter_queue_and_the_consumer_keeps_going()
    {
        using var api = new MessagingHubApiFactory(database, broker);
        await using var guest1 = await HubClient.ConnectAsync(api, await BookingsHubTests.TokenAsync(api, "guest1"));
        using var client = await api.CreateClientAsAsync("guest1");
        await BookingsHubTests.BookAsync(client, 5, D(165), D(166)); // the topology exists once something was consumed

        await using var admin = await broker.ConnectAsAdminAsync(Ct);
        await using var channel = await admin.CreateChannelAsync(cancellationToken: Ct);
        await channel.BasicPublishAsync(string.Empty, RealtimePushSetup.Queue, Encoding.UTF8.GetBytes("{not json"), Ct);

        var deadline = DateTime.UtcNow.AddSeconds(15);
        uint dead = 0;
        while (DateTime.UtcNow < deadline && dead == 0)
        {
            dead = (await channel.QueueDeclarePassiveAsync("booking.dead-letter", Ct)).MessageCount;
            await Task.Delay(200, Ct);
        }

        dead.ShouldBeGreaterThan(0u);
        var id = await BookingsHubTests.BookAsync(client, 5, D(167), D(168));
        (await guest1.NextAsync(id)).Status.ShouldBe("Confirmed");
    }

    [Theory]
    [InlineData("booking.events")]
    [InlineData("booking.snoop")]
    [InlineData("notification.booking-created.v1")]
    public async Task The_booking_user_cannot_declare_queues_outside_its_push_queue(string queue)
    {
        await using var connection = await broker.ConnectAsync(RabbitMqFixture.BookingUser, RabbitMqFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: Ct));

        error.ShutdownReason!.ReplyCode.ShouldBe((ushort)403);
    }

    [Fact]
    public async Task The_booking_user_cannot_read_other_consumers_queues()
    {
        await using var admin = await broker.ConnectAsAdminAsync(Ct);
        await using (var setup = await admin.CreateChannelAsync(cancellationToken: Ct))
        {
            await setup.QueueDeclareAsync("notification.f66-probe", durable: true, exclusive: false, autoDelete: false, cancellationToken: Ct);
        }

        await using var connection = await broker.ConnectAsync(RabbitMqFixture.BookingUser, RabbitMqFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            channel.BasicGetAsync("notification.f66-probe", autoAck: true, Ct));

        error.ShutdownReason!.ReplyCode.ShouldBe((ushort)403);
        await using var cleanup = await admin.CreateChannelAsync(cancellationToken: Ct);
        await cleanup.QueueDeleteAsync("notification.f66-probe", cancellationToken: Ct);
    }

    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class MessagingHubApiFactory(PostgresFixture database, RabbitMqFixture broker) : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Jwt:SigningKey", TestKeys.IssuerPem);
            builder.UseSetting("RabbitMq:Host", broker.Host);
            builder.UseSetting("RabbitMq:Port", broker.Port.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:Username", RabbitMqFixture.BookingUser);
            builder.UseSetting("RabbitMq:Password", RabbitMqFixture.BookingPassword);
            builder.UseSetting("Outbox:PollInterval", "00:00:00.100");
        }
    }
}
