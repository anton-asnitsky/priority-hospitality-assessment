using System.Net.Http.Json;
using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace Loyalty.IntegrationTests;

/// <summary>
/// F-71 end to end: booking events over RabbitMQ earn, adjust and reverse points exactly once; an Admin's credit
/// promotes the member and the tier change leaves through the outbox as <c>LoyaltyTierChanged</c> on
/// <c>loyalty.events</c>; <c>GuestErased</c> closes the member (404) and later events change nothing.
/// </summary>
[Collection(LoyaltyTestGroup.Name)]
public sealed class PointsFlowTests(LoyaltyFixture fixture) : IAsyncLifetime
{
    private const string TierQueue = "it.loyalty-tier-changed";
    private readonly LoyaltyApiFactory _api = new(fixture, messaging: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var consumer = _api.Services.GetRequiredService<ConsumerHostStatus>();
        for (var i = 0; i < 200 && !consumer.Consuming; i++)
        {
            await Task.Delay(100, Ct);
        }

        consumer.Consuming.ShouldBeTrue($"loyalty-api did not start consuming ({consumer.LastError})");

        // Stands in for notification-worker's queue, so tier changes are routable.
        await using var connection = await fixture.ConnectAsync("admin", "test-only-admin", Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);
        await channel.QueueDeclareAsync(TierQueue, durable: false, exclusive: false, autoDelete: false, cancellationToken: Ct);
        await channel.QueueBindAsync(TierQueue, LoyaltyEvents.Exchange, LoyaltyEvents.TierChangedRoutingKey, cancellationToken: Ct);
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Booking_events_earn_adjust_and_reverse_once()
    {
        var (guest, booking) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, booking, 1, Created(booking, guest, checkIn, 3, 450m), Ct);
        // A redelivery of the same version changes nothing.
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, booking, 1, Created(booking, guest, checkIn, 3, 450m), Ct);
        await WaitForLedgerAsync(guest, 1);

        using var client = _api.CreateClient().Authorize(TestTokens.Guest(guest));
        var member = await client.GetFromJsonAsync<JsonElement>(new Uri($"/api/loyalty/members/{guest}", UriKind.Relative), Ct);
        member.GetProperty("pointsBalance").GetInt32().ShouldBe(0);
        member.GetProperty("pendingPoints").GetInt32().ShouldBe(4500);

        await fixture.PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, booking, 2, DatesChanged(booking, guest, checkIn, 4, 600m), Ct);
        await WaitForLedgerAsync(guest, 2);
        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, booking, 3, Cancelled(booking, guest, checkIn, 4, 600m), Ct);
        await WaitForLedgerAsync(guest, 3);

        var ledger = await client.GetFromJsonAsync<JsonElement>(new Uri($"/api/loyalty/members/{guest}/ledger", UriKind.Relative), Ct);
        ledger.GetProperty("total").GetInt32().ShouldBe(3);
        ledger.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("kind").GetString(), e.GetProperty("points").GetInt32()))
            .ShouldBe([("Reverse", -6000), ("Adjust", 1500), ("Earn", 4500)]);
        member = await client.GetFromJsonAsync<JsonElement>(new Uri($"/api/loyalty/members/{guest}", UriKind.Relative), Ct);
        member.GetProperty("pendingPoints").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task A_promotion_is_published_as_loyalty_tier_changed()
    {
        var guest = Guid.CreateVersion7();
        using var admin = _api.CreateClient().Authorize(TestTokens.Admin());

        var response = await admin.PostAsJsonAsync(new Uri($"/api/loyalty/members/{guest}/adjustments", UriKind.Relative), new { points = 10_000, reason = "Goodwill" }, Ct);
        response.EnsureSuccessStatusCode();

        var envelope = await NextTierChangeAsync(guest);
        envelope.Producer.ShouldBe(LoyaltyEvents.Producer);
        envelope.EventType.ShouldBe(LoyaltyEvents.TierChanged);
        envelope.StreamId.ShouldBe(LoyaltyEvents.StreamId(guest));
        envelope.StreamVersion.ShouldBe(1);
        var data = envelope.Data.Deserialize<LoyaltyTierChangedV1>(JsonSerializerOptions.Web)!;
        data.ShouldBe(data with { GuestId = guest, PreviousTier = null, Tier = "Gold", PointsBalance = 10_000 });
    }

    [Fact]
    public async Task Guest_erased_closes_the_member()
    {
        var (guest, booking) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, booking, 1, Created(booking, guest, checkIn, 2, 200m), Ct);
        await WaitForLedgerAsync(guest, 1);

        await fixture.PublishAsync(BookingEvents.GuestErasedRoutingKey, BookingEvents.GuestErased, guest, 1,
            new GuestErasedV1(guest, DateTimeOffset.UtcNow, "Guest", ["bookings"]), Ct);
        await WaitAsync(async db => await db.Members.AnyAsync(m => m.GuestId == guest && m.ErasedAt != null, Ct));
        await fixture.PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, booking, 2, DatesChanged(booking, guest, checkIn, 3, 300m), Ct);

        using var client = _api.CreateClient().Authorize(TestTokens.Staff());
        var response = await client.GetAsync(new Uri($"/api/loyalty/members/{guest}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("member_erased");
        await Task.Delay(1000, Ct);
        await using var db = fixture.CreateMigratorContext();
        (await db.PointsLedger.CountAsync(e => e.GuestId == guest, Ct)).ShouldBe(1);
    }

    private async Task<EventEnvelope> NextTierChangeAsync(Guid guest)
    {
        await using var connection = await fixture.ConnectAsync("admin", "test-only-admin", Ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);
        for (var i = 0; i < 100; i++)
        {
            if (await channel.BasicGetAsync(TierQueue, autoAck: true, Ct) is { } message)
            {
                var envelope = JsonSerializer.Deserialize<EventEnvelope>(message.Body.Span, JsonSerializerOptions.Web)!;
                if (envelope.StreamId == LoyaltyEvents.StreamId(guest))
                {
                    return envelope;
                }

                continue;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("No LoyaltyTierChanged arrived.");
    }

    private Task WaitForLedgerAsync(Guid guest, int count) =>
        WaitAsync(async db => await db.PointsLedger.CountAsync(e => e.GuestId == guest, Ct) >= count);

    private async Task WaitAsync(Func<Loyalty.Api.Infrastructure.Persistence.LoyaltyDbContext, Task<bool>> done)
    {
        for (var i = 0; i < 100; i++)
        {
            await using var db = fixture.CreateMigratorContext();
            if (await done(db))
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("loyalty-api did not process the events in time.");
    }

    private static BookingCreatedV1 Created(Guid booking, Guid guest, DateOnly checkIn, int nights, decimal total) =>
        new(booking, 1, guest, 5, "201", "Deluxe", checkIn, checkIn.AddDays(nights), nights, "Confirmed", total, "USD", "Static", null);

    private static BookingDatesChangedV1 DatesChanged(Guid booking, Guid guest, DateOnly checkIn, int nights, decimal total) =>
        new(booking, 1, guest, new BookingStayV1(5, "201", "Deluxe", checkIn, checkIn.AddDays(nights), nights, total),
            new BookingStayV1(5, "201", "Deluxe", checkIn, checkIn.AddDays(3), 3, 450m), "USD", "Static", null);

    private static BookingCancelledV1 Cancelled(Guid booking, Guid guest, DateOnly checkIn, int nights, decimal total) =>
        new(booking, 1, guest, 5, "Deluxe", checkIn, checkIn.AddDays(nights), nights, total, "USD", DateTimeOffset.UtcNow, "Guest");
}
