using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Booking.Contracts;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Guests;
using Booking.IntegrationTests.Persistence;
using Json.Schema;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace Booking.IntegrationTests.Messaging;

/// <summary>
/// F-52 (ADR 0006) end to end: a booking change writes its outbox row in the same transaction, the relay publishes it
/// to <c>booking.events</c> with confirms as the least-privilege <c>booking</c> user, and the message matches the
/// JSON Schemas in <c>docs/architecture/events</c> (ADR 0019).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class OutboxTests(PostgresFixture database, RabbitMqFixture broker) : IClassFixture<RabbitMqFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_booking_lifecycle_publishes_three_events_that_match_the_schemas()
    {
        await using var admin = await broker.ConnectAsAdminAsync(Ct);
        await using var channel = await admin.CreateChannelAsync(cancellationToken: Ct);
        await channel.ExchangeDeclareAsync(BookingEvents.Exchange, ExchangeType.Topic, durable: true, cancellationToken: Ct);
        var queue = (await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true, cancellationToken: Ct)).QueueName;
        await channel.QueueBindAsync(queue, BookingEvents.Exchange, "*.v1", cancellationToken: Ct);

        using var api = new MessagingApiFactory(database, broker);
        using var client = await api.CreateClientAsAsync("guest1");
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "f52-lifecycle");
        var id = await BookAsync(client, 3, D(545), D(547));
        using (var changed = await client.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 4, checkIn = D(545), checkOut = D(548) }, Ct))
        {
            changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var cancelled = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var messages = await ReceiveAsync(channel, queue, BookingEvents.StreamId(id), count: 3);

        messages.Select(m => m.RoutingKey).ShouldBe([BookingEvents.CreatedRoutingKey, BookingEvents.DatesChangedRoutingKey, BookingEvents.CancelledRoutingKey]);
        foreach (var (message, version) in messages.Select((m, i) => (m, i + 1)))
        {
            var envelope = JsonNode.Parse(message.Body)!;
            envelope["streamVersion"]!.GetValue<int>().ShouldBe(version);
            envelope["correlationId"]!.GetValue<string>().ShouldBe("f52-lifecycle");
            envelope["producer"]!.GetValue<string>().ShouldBe("booking");
            message.Properties.MessageId.ShouldBe(envelope["eventId"]!.GetValue<string>());
            message.Properties.Type.ShouldBe(envelope["eventType"]!.GetValue<string>());
            message.Properties.CorrelationId.ShouldBe("f52-lifecycle");
            message.Properties.ContentType.ShouldBe("application/json");
            message.Properties.DeliveryMode.ShouldBe(DeliveryModes.Persistent);
            Header(message, "X-Correlation-ID").ShouldBe("f52-lifecycle");
            message.Properties.Headers!["x-event-version"].ShouldBe(1);
            Header(message, "traceparent").ShouldMatch("^00-[0-9a-f]{32}-[0-9a-f]{16}-0[01]$");

            var result = EventSchemas.Evaluate(message.RoutingKey, envelope);
            result.IsValid.ShouldBeTrue(EventSchemas.Errors(result));
        }

        var created = JsonNode.Parse(messages[0].Body)!["data"]!;
        created["roomNumber"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
        created["nights"]!.GetValue<int>().ShouldBe(2);
        created["createdByRole"]!.GetValue<string>().ShouldBe("Guest");
        created["priceSource"]!.GetValue<string>().ShouldBe("Static");
        var changedData = JsonNode.Parse(messages[1].Body)!["data"]!;
        changedData["previous"]!["roomId"]!.GetValue<int>().ShouldBe(3);
        changedData["current"]!["roomId"]!.GetValue<int>().ShouldBe(4);
        changedData["current"]!["nights"]!.GetValue<int>().ShouldBe(3);
        JsonNode.Parse(messages[2].Body)!["data"]!["totalAmount"]!.GetValue<decimal>().ShouldBe(300m, "the total at cancellation");

        // No personal data on the wire (T-39): the guest's name and e-mail are only in the Guests table.
        messages.ShouldAllBe(m => !m.Body.Contains('@', StringComparison.Ordinal) && !m.Body.Contains("Avery", StringComparison.Ordinal));

        await using var context = database.CreateAppContext();
        var rows = (await context.OutboxMessages.AsNoTracking().ToListAsync(Ct))
            .Where(row => row.Payload.Contains(id.ToString(), StringComparison.Ordinal))
            .ToList();
        rows.Count.ShouldBe(3);
        rows.ShouldAllBe(row => row.PublishedAt != null && row.LastError == null && row.AttemptCount == 1);

        // F-54: each message carries the id and version of its event in the event store.
        var stored = await context.BookingEvents.AsNoTracking()
            .Where(e => e.StreamId == BookingEvents.StreamId(id))
            .OrderBy(e => e.StreamVersion)
            .ToListAsync(Ct);
        messages.Select(m => JsonNode.Parse(m.Body)!["eventId"]!.GetValue<string>())
            .ShouldBe(stored.Select(e => e.EventId.ToString()));
        stored.Select(e => e.StreamVersion).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task Erasing_a_guest_publishes_guest_erased_without_personal_data()
    {
        await using var admin = await broker.ConnectAsAdminAsync(Ct);
        await using var channel = await admin.CreateChannelAsync(cancellationToken: Ct);
        await channel.ExchangeDeclareAsync(BookingEvents.Exchange, ExchangeType.Topic, durable: true, cancellationToken: Ct);
        var queue = (await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true, cancellationToken: Ct)).QueueName;
        await channel.QueueBindAsync(queue, BookingEvents.Exchange, BookingEvents.GuestErasedRoutingKey, cancellationToken: Ct);
        var guestId = await TestGuests.InsertAsync(database, Ct);

        using var api = new MessagingApiFactory(database, broker);
        using var client = await api.CreateClientAsAsync("admin");
        using (var erased = await TestGuests.EraseAsync(client, guestId, Ct))
        {
            erased.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var message = (await ReceiveAsync(channel, queue, $"guest-{guestId}", count: 1)).ShouldHaveSingleItem();
        message.RoutingKey.ShouldBe(BookingEvents.GuestErasedRoutingKey);
        var envelope = JsonNode.Parse(message.Body)!;
        var result = EventSchemas.Evaluate(message.RoutingKey, envelope);
        result.IsValid.ShouldBeTrue(EventSchemas.Errors(result));
        envelope["eventType"]!.GetValue<string>().ShouldBe(BookingEvents.GuestErased);
        envelope["data"]!["guestId"]!.GetValue<string>().ShouldBe(guestId.ToString());
        envelope["data"]!["requestedByRole"]!.GetValue<string>().ShouldBe("Admin");
        message.Body.ShouldNotContain(TestGuests.FirstName);
        message.Body.ShouldNotContain("@", Case.Sensitive);
    }

    [Fact]
    public async Task An_unroutable_message_stays_in_the_outbox_with_a_backoff()
    {
        var eventId = Guid.CreateVersion7();
        await using (var context = database.CreateAppContext())
        {
            context.OutboxMessages.Add(TestRow(eventId, routingKey: "unroutable.test", DateTimeOffset.UtcNow));
            await context.SaveChangesAsync(Ct);
        }

        using var api = new MessagingApiFactory(database, broker);
        using var client = api.CreateClient();

        OutboxMessage row;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        do
        {
            await Task.Delay(200, Ct);
            await using var context = database.CreateAppContext();
            row = await context.OutboxMessages.AsNoTracking().SingleAsync(m => m.EventId == eventId, Ct);
        }
        while (row.LastError is null && DateTime.UtcNow < deadline);

        row.PublishedAt.ShouldBeNull("mandatory: a message no queue takes is not lost");
        row.AttemptCount.ShouldBeGreaterThanOrEqualTo(1);
        row.LastError.ShouldNotBeNull().ShouldContain("Return");
        row.NextAttemptAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMilliseconds(-500));
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        (await ready.Content.ReadAsStringAsync(Ct)).ShouldBe("Degraded");

        await using (var context = database.CreateAppContext())
        {
            // Out of the way of the other tests.
            await context.OutboxMessages.Where(m => m.EventId == eventId)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.PublishedAt, DateTimeOffset.UtcNow), Ct);
        }
    }

    [Fact]
    public async Task Outbox_claim_leases_disjoint_batches_oldest_first()
    {
        var old = DateTimeOffset.UtcNow.AddHours(-1);
        var ids = new[] { Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7() };
        await using var context = database.CreateAppContext();
        for (var i = 0; i < ids.Length; i++)
        {
            context.OutboxMessages.Add(TestRow(ids[i], "claim.test", old.AddSeconds(i)));
        }

        await context.SaveChangesAsync(Ct);

        var first = await ClaimAsync(context, 2);
        var second = await ClaimAsync(context, 500);
        var third = await ClaimAsync(context, 500);

        first.Select(m => m.EventId).ShouldBe(ids[..2]);
        first.ShouldAllBe(m => m.AttemptCount == 1 && m.NextAttemptAt > DateTimeOffset.UtcNow.AddSeconds(50));
        second.Select(m => m.EventId).ShouldContain(ids[2]);
        second.Select(m => m.EventId).ShouldNotContain(ids[0], "leased rows are invisible until the lease ends");
        third.Select(m => m.EventId).ShouldNotContain(ids[2]);

        await context.OutboxMessages.Where(m => ids.Contains(m.EventId))
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.PublishedAt, DateTimeOffset.UtcNow), Ct);
    }

    [Fact]
    public async Task A_claim_skips_rows_another_relay_has_locked()
    {
        var eventId = Guid.CreateVersion7();
        await using var holder = database.CreateAppContext();
        holder.OutboxMessages.Add(TestRow(eventId, "lock.test", DateTimeOffset.UtcNow.AddHours(-2)));
        await holder.SaveChangesAsync(Ct);
        await using (var transaction = await holder.Database.BeginTransactionAsync(Ct))
        {
            await holder.Database.ExecuteSqlAsync($"""SELECT 1 FROM "OutboxMessages" WHERE "EventId" = {eventId} FOR UPDATE""", Ct);

            await using var other = database.CreateAppContext();
            var claimed = await ClaimAsync(other, 500);

            claimed.Select(m => m.EventId).ShouldNotContain(eventId);
            await transaction.RollbackAsync(Ct);
        }

        await holder.OutboxMessages.Where(m => m.EventId == eventId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.PublishedAt, DateTimeOffset.UtcNow), Ct);
    }

    [Fact]
    public async Task Without_a_broker_nothing_is_enqueued()
    {
        using var api = new BookingApiFactory(database);
        using var client = await api.CreateClientAsAsync("guest1");

        var id = await BookAsync(client, 5, D(545), D(546));

        await using var context = database.CreateAppContext();
        (await context.OutboxMessages.AsNoTracking().ToListAsync(Ct))
            .ShouldNotContain(row => row.Payload.Contains(id.ToString(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("booking.events")]
    [InlineData("notification.dlx")]
    [InlineData("amq.topic")]
    public async Task The_booking_user_cannot_declare_or_redeclare_any_exchange(string exchange)
    {
        await using var connection = await broker.ConnectAsync(RabbitMqFixture.BookingUser, RabbitMqFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            channel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, durable: true, cancellationToken: Ct));

        error.ShutdownReason!.ReplyCode.ShouldBe((ushort)403, "ACCESS_REFUSED (T-38)");
    }

    [Fact]
    public async Task The_booking_user_cannot_delete_its_exchange()
    {
        await using var connection = await broker.ConnectAsync(RabbitMqFixture.BookingUser, RabbitMqFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            channel.ExchangeDeleteAsync(BookingEvents.Exchange, cancellationToken: Ct));

        error.ShutdownReason!.ReplyCode.ShouldBe((ushort)403, "consumers' bindings must survive a compromised producer (T-38)");
    }

    [Fact]
    public async Task The_booking_user_cannot_read_any_queue()
    {
        await using var connection = await broker.ConnectAsync(RabbitMqFixture.BookingUser, RabbitMqFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);

        var error = await Should.ThrowAsync<RabbitMQ.Client.Exceptions.OperationInterruptedException>(() =>
            channel.QueueDeclareAsync("booking.snoop", durable: true, exclusive: false, autoDelete: false, cancellationToken: Ct));

        error.ShutdownReason!.ReplyCode.ShouldBe((ushort)403);
    }

    /// <summary>A date <paramref name="days"/> after today; 545..548 is used by no other test (the booking horizon is 18 months).</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<Guid> BookAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Task<List<OutboxMessage>> ClaimAsync(BookingDbContext context, int batch) =>
        context.OutboxMessages.FromSql($"SELECT * FROM public.outbox_claim({batch}, 60)").AsNoTracking().ToListAsync(Ct)
            .ContinueWith(t => t.Result.OrderBy(m => m.Id).ToList(), Ct, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

    private static OutboxMessage TestRow(Guid eventId, string routingKey, DateTimeOffset at) => new()
    {
        EventId = eventId,
        EventType = "TestEvent",
        RoutingKey = routingKey,
        Payload = $$"""{"eventId":"{{eventId}}","version":1,"correlationId":"test"}""",
        Headers = "{}",
        OccurredAt = at,
        NextAttemptAt = at,
    };

    private static string Header(Received message, string name) =>
        message.Properties.Headers![name] is byte[] bytes ? Encoding.UTF8.GetString(bytes) : string.Empty;

    private static async Task<List<Received>> ReceiveAsync(IChannel channel, string queue, string streamId, int count)
    {
        var received = new List<Received>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (received.Count < count && DateTime.UtcNow < deadline)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true, Ct);
            if (result is null)
            {
                await Task.Delay(100, Ct);
                continue;
            }

            var body = Encoding.UTF8.GetString(result.Body.Span);
            if (body.Contains(streamId, StringComparison.Ordinal))
            {
                received.Add(new Received(result.RoutingKey, result.BasicProperties, body));
            }
        }

        received.Count.ShouldBe(count, $"events of {streamId} within 30 s");
        return [.. received.OrderBy(m => JsonNode.Parse(m.Body)!["streamVersion"]!.GetValue<int>())];
    }

    private sealed record Received(string RoutingKey, IReadOnlyBasicProperties Properties, string Body);

    private sealed class MessagingApiFactory(PostgresFixture database, RabbitMqFixture broker) : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("RabbitMq:Host", broker.Host);
            builder.UseSetting("RabbitMq:Port", broker.Port.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:Username", RabbitMqFixture.BookingUser);
            builder.UseSetting("RabbitMq:Password", RabbitMqFixture.BookingPassword);
            builder.UseSetting("Outbox:PollInterval", "00:00:00.100");
        }
    }
}

/// <summary>The committed event schemas (ADR 0019), loaded once with the envelope they reference.</summary>
internal static class EventSchemas
{
    private static readonly Lazy<Dictionary<string, JsonSchema>> Schemas = new(Load);

    public static EvaluationResults Evaluate(string routingKey, JsonNode envelope) =>
        Schemas.Value[routingKey].Evaluate(JsonSerializer.SerializeToElement(envelope), new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true,
        });

    public static string Errors(EvaluationResults results) =>
        string.Join("; ", (results.Details ?? []).Where(d => d.Errors is not null)
            .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));

    private static Dictionary<string, JsonSchema> Load()
    {
        var folder = Path.Combine(PostgresFixture.RepositoryRoot(), "docs", "architecture", "events");
        SchemaRegistry.Global.Register(JsonSchema.FromFile(Path.Combine(folder, "envelope.v1.schema.json")));
        return new Dictionary<string, JsonSchema>(StringComparer.Ordinal)
        {
            [BookingEvents.CreatedRoutingKey] = JsonSchema.FromFile(Path.Combine(folder, "booking-created.v1.schema.json")),
            [BookingEvents.DatesChangedRoutingKey] = JsonSchema.FromFile(Path.Combine(folder, "booking-dates-changed.v1.schema.json")),
            [BookingEvents.CancelledRoutingKey] = JsonSchema.FromFile(Path.Combine(folder, "booking-cancelled.v1.schema.json")),
            [BookingEvents.GuestErasedRoutingKey] = JsonSchema.FromFile(Path.Combine(folder, "guest-erased.v1.schema.json")),
        };
    }
}
