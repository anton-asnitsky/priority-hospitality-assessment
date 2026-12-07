using System.Net.Http.Json;
using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pricing.Api.Domain;
using Pricing.Api.Infrastructure.Inventory;

namespace Pricing.IntegrationTests;

/// <summary>
/// F-53 occupancy rule end to end: booking events over RabbitMQ build the projection, the inventory comes from
/// booking-api (faked), and the quote adds +20 % on nights above 80 % of the Suites (4) booked, i.e. all 4.
/// </summary>
[Collection(PricingTestGroup.Name)]
public sealed class OccupancyTests(PricingFixture fixture) : IAsyncLifetime
{
    private readonly PricingApiFactory _api = new(fixture, occupancy: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _ = _api.Services;
        var consumer = _api.Services.GetRequiredService<ConsumerHostStatus>();
        var inventory = _api.Services.GetRequiredService<InventoryStatus>();
        for (var i = 0; i < 200 && !(consumer.Consuming && inventory.LoadedAt is not null); i++)
        {
            await Task.Delay(100, Ct);
        }

        consumer.Consuming.ShouldBeTrue($"pricing-api did not start consuming ({consumer.LastError})");
        inventory.LoadedAt.ShouldNotBeNull();
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Fully_booked_nights_get_the_occupancy_surcharge_and_a_cancellation_removes_it()
    {
        var bookings = Enumerable.Range(0, 4).Select(_ => Guid.CreateVersion7()).ToList();
        foreach (var id in bookings)
        {
            // Three of the four Suites from 2028-03-01, the fourth only the first night.
            var checkOut = id == bookings[3] ? "2028-03-02" : "2028-03-03";
            await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, id, 1, Created(id, "Suite", "2028-03-01", checkOut), Ct);
        }

        await WaitForStaysAsync(bookings, version: 1);
        var quote = await QuoteAsync("Suite", "2028-03-01", "2028-03-03");
        quote.Select(n => n.Rate).ShouldBe([120m, 100m]);
        quote[0].Rules.ShouldBe(["occupancy"]);

        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, bookings[3], 2,
            Cancelled(bookings[3], "Suite", "2028-03-01", "2028-03-02"), Ct);
        await WaitForStaysAsync([bookings[3]], version: 2);

        (await QuoteAsync("Suite", "2028-03-01", "2028-03-03")).Select(n => n.Rate).ShouldBe([100m, 100m]);
        // Other room types are unaffected by Suite occupancy.
        (await QuoteAsync("Deluxe", "2028-03-01", "2028-03-02")).Single().Rate.ShouldBe(100m);
    }

    [Fact]
    public async Task A_late_or_repeated_event_never_overwrites_a_newer_state()
    {
        var id = Guid.CreateVersion7();

        // Queues are independent: the cancellation (version 3) may arrive before the creation (1) and a change (2).
        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, id, 3, Cancelled(id, "Deluxe", "2028-05-01", "2028-05-03"), Ct);
        await WaitForStaysAsync([id], version: 3);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, id, 1, Created(id, "Deluxe", "2028-05-01", "2028-05-03"), Ct);
        await fixture.PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, id, 2, DatesChanged(id, "Deluxe", "2028-05-02", "2028-05-04"), Ct);
        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, id, 3, Cancelled(id, "Deluxe", "2028-05-01", "2028-05-03"), Ct);
        await Task.Delay(1500, Ct);

        await using var db = fixture.CreateAppContext();
        var stay = await db.BookedStays.AsNoTracking().SingleAsync(s => s.BookingId == id, Ct);
        stay.Cancelled.ShouldBeTrue();
        stay.StreamVersion.ShouldBe(3);
        stay.CheckIn.ShouldBe(new DateOnly(2028, 5, 1));
    }

    [Fact]
    public async Task A_date_change_moves_the_occupied_nights()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.CreateVersion7()).ToList();
        foreach (var id in ids)
        {
            await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, id, 1, Created(id, "Standard", "2028-07-10", "2028-07-11"), Ct);
        }

        await fixture.PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, ids[0], 2, DatesChanged(ids[0], "Standard", "2028-07-11", "2028-07-12"), Ct);
        await WaitForStaysAsync(ids.Skip(1).ToList(), version: 1);
        await WaitForStaysAsync([ids[0]], version: 2);

        (await QuoteAsync("Standard", "2028-07-10", "2028-07-12")).Select(n => n.Rate).ShouldBe([100m, 100m]);
    }

    [Fact]
    public async Task A_malformed_event_is_dead_lettered_without_retries()
    {
        await using var connection = await fixture.ConnectAsync("booking", PricingFixture.BookingPassword, Ct);
        await using var channel = await connection.CreateChannelAsync(
            new RabbitMQ.Client.CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), Ct);
        await channel.BasicPublishAsync(BookingEvents.Exchange, BookingEvents.CreatedRoutingKey, mandatory: true,
            new RabbitMQ.Client.BasicProperties { MessageId = Guid.CreateVersion7().ToString() }, "not json"u8.ToArray(), Ct);

        await using var pricing = await fixture.ConnectAsync("pricing", PricingFixture.PricingBrokerPassword, Ct);
        await using var reader = await pricing.CreateChannelAsync(cancellationToken: Ct);
        RabbitMQ.Client.BasicGetResult? dead = null;
        for (var i = 0; i < 50 && dead is null; i++)
        {
            dead = await reader.BasicGetAsync("pricing.dead-letter", autoAck: true, Ct);
            await Task.Delay(100, Ct);
        }

        dead.ShouldNotBeNull();
        System.Text.Encoding.UTF8.GetString(dead.Body.Span).ShouldBe("not json");
    }

    [Fact]
    public async Task The_inventory_is_replaced_from_booking_api()
    {
        var sync = new RoomInventorySync(
            _api.Services.GetRequiredService<IServiceScopeFactory>(), new InventoryStatus(),
            _api.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<BookingApiOptions>>(), TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RoomInventorySync>.Instance);
        var original = await _api.Inventory.ListAsync(Ct);
        try
        {
            // Room 12 removed, room 11 in maintenance: 2 of the 4 Suites sellable.
            _api.Inventory.Set([.. original.Where(r => r.RoomId < 11), new InventoryRoom(11, 1, "Suite", "Maintenance")]);
            await sync.SyncOnceAsync(Ct);

            await using var db = fixture.CreateAppContext();
            (await db.RoomInventory.CountAsync(Ct)).ShouldBe(11);
            (await db.RoomInventory.SingleAsync(r => r.RoomId == 11, Ct)).Status.ShouldBe("Maintenance");
        }
        finally
        {
            _api.Inventory.Set(original);
            await sync.SyncOnceAsync(Ct);
        }
    }

    private async Task<List<(decimal Rate, string[] Rules)>> QuoteAsync(string roomType, string checkIn, string checkOut)
    {
        using var client = _api.CreateClient();
        var quote = await client.GetFromJsonAsync<JsonElement>(QuoteApiTests.Quote($"roomType={roomType}&checkin={checkIn}&checkout={checkOut}"), Ct);
        return quote.GetProperty("nights").EnumerateArray()
            .Select(n => (n.GetProperty("rate").GetDecimal(), n.GetProperty("appliedRules").EnumerateArray().Select(r => r.GetString()!).ToArray()))
            .ToList();
    }

    private async Task WaitForStaysAsync(List<Guid> ids, int version)
    {
        for (var i = 0; i < 100; i++)
        {
            await using var db = fixture.CreateAppContext();
            if (await db.BookedStays.CountAsync(s => ids.Contains(s.BookingId) && s.StreamVersion >= version, Ct) == ids.Count)
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new ShouldAssertException($"stays of {ids.Count} bookings did not reach version {version}");
    }

    private static object Created(Guid id, string roomType, string checkIn, string checkOut) => new
    {
        bookingId = id,
        hotelId = 1,
        guestId = Guid.CreateVersion7(),
        roomId = 9,
        roomNumber = "301",
        roomType,
        checkIn,
        checkOut,
        nights = 1,
        status = "Confirmed",
        totalAmount = 100m,
        currency = "USD",
        priceSource = "Static",
    };

    private static object DatesChanged(Guid id, string roomType, string checkIn, string checkOut) => new
    {
        bookingId = id,
        hotelId = 1,
        guestId = Guid.CreateVersion7(),
        current = new { roomId = 9, roomNumber = "301", roomType, checkIn, checkOut, nights = 1, totalAmount = 100m },
        previous = new { roomId = 9, roomNumber = "301", roomType, checkIn, checkOut, nights = 1, totalAmount = 100m },
        currency = "USD",
        priceSource = "Static",
    };

    private static object Cancelled(Guid id, string roomType, string checkIn, string checkOut) => new
    {
        bookingId = id,
        hotelId = 1,
        guestId = Guid.CreateVersion7(),
        roomId = 9,
        roomType,
        checkIn,
        checkOut,
        nights = 1,
        totalAmount = 100m,
        currency = "USD",
        cancelledAt = DateTimeOffset.UtcNow,
        priceSource = "Static",
    };
}
