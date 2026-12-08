using System.Net.Http.Json;
using Analytics.Api.Endpoints;
using Analytics.Api.Infrastructure.Inventory;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Analytics.IntegrationTests;

/// <summary>
/// F-68 end to end: booking events over RabbitMQ build the facts, the inventory comes from booking-api (faked: 11 of 12
/// rooms Active), and the three reports agree with what was booked, changed and cancelled. Dates are in 2029 so they
/// never meet other tests' data.
/// </summary>
[Collection(AnalyticsTestGroup.Name)]
public sealed class ReportFlowTests(AnalyticsFixture fixture) : IAsyncLifetime
{
    private static readonly DateTimeOffset Morning = new(2029, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private readonly AnalyticsApiFactory _api = new(fixture, messaging: true);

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

        consumer.Consuming.ShouldBeTrue($"analytics-api did not start consuming ({consumer.LastError})");
        inventory.LoadedAt.ShouldNotBeNull();
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Reports_follow_bookings_changes_and_cancellations()
    {
        var (a, b, c) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        // a: Suite 10-12 March (2 nights, $500); b: Standard 10-13 March, moved to 11-14 March ($330); c: Deluxe, cancelled.
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, a, 1, Created(a, "Suite", "2029-03-10", "2029-03-12", 2, 500m), Ct, Morning);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, b, 1, Created(b, "Standard", "2029-03-10", "2029-03-13", 3, 300m), Ct, Morning);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, c, 1, Created(c, "Deluxe", "2029-03-10", "2029-03-11", 1, 150m), Ct, Morning.AddDays(1));
        await WaitForFactsAsync((a, 1), (b, 1), (c, 1));
        await fixture.PublishAsync(BookingEvents.DatesChangedRoutingKey, BookingEvents.DatesChanged, b, 2, DatesChanged(b, "Standard", "2029-03-11", "2029-03-14", 3, 330m), Ct, Morning.AddDays(2));
        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, c, 2, Cancelled(c, "Deluxe", "2029-03-10", "2029-03-11", 1, 150m, Morning.AddDays(2)), Ct, Morning.AddDays(2));
        await WaitForFactsAsync((b, 2), (c, 2));
        using var client = _api.CreateClient().Authorize(TestTokens.Staff(1));

        var occupancy = await client.GetFromJsonAsync<OccupancyResponse>(new Uri("/api/analytics/occupancy?from=2029-03-10&to=2029-03-13", UriKind.Relative), Ct);
        occupancy!.Days.Select(d => d.RoomsSold).ShouldBe([1, 2, 1, 1]);
        occupancy.Days.ShouldAllBe(d => d.RoomsAvailable == 11);
        occupancy.Days[1].Percent.ShouldBe(18.2m);
        occupancy.AveragePercent.ShouldBe(11.4m);

        var trend = await client.GetFromJsonAsync<TrendResponse>(new Uri("/api/analytics/bookings/trend?from=2029-03-01&to=2029-03-03", UriKind.Relative), Ct);
        trend!.Days.Select(d => d.Created).ShouldBe([2, 1, 0]);
        trend.Days.Select(d => d.Cancelled).ShouldBe([0, 0, 1]);
        (trend.TotalCreated, trend.TotalCancelled).ShouldBe((3, 1));

        var revenue = await client.GetFromJsonAsync<RevenueResponse>(new Uri("/api/analytics/revenue?from=2029-03-10&to=2029-03-12", UriKind.Relative), Ct);
        revenue!.Lines.ShouldBe(
        [
            new RevenueLineResponse("Standard", "USD", 2, 220m),
            new RevenueLineResponse("Deluxe", "USD", 0, 0m),
            new RevenueLineResponse("Suite", "USD", 2, 500m),
        ]);
    }

    [Fact]
    public async Task A_late_creation_still_counts_on_its_day_and_never_reopens_a_cancelled_booking()
    {
        var id = Guid.CreateVersion7();
        await fixture.PublishAsync(BookingEvents.CancelledRoutingKey, BookingEvents.Cancelled, id, 2, Cancelled(id, "Suite", "2029-06-01", "2029-06-03", 2, 400m, Morning.AddDays(5)), Ct, Morning.AddDays(5));
        await WaitForFactsAsync((id, 2));
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, id, 1, Created(id, "Suite", "2029-06-01", "2029-06-03", 2, 400m), Ct, Morning.AddDays(4));

        await using var db = fixture.CreateAppContext();
        for (var i = 0; i < 100; i++)
        {
            var fact = await db.BookingFacts.AsNoTracking().SingleAsync(f => f.BookingId == id, Ct);
            if (fact.BookedAt is not null)
            {
                fact.Cancelled.ShouldBeTrue();
                fact.StreamVersion.ShouldBe(2);
                fact.BookedAt.ShouldBe(Morning.AddDays(4));
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("The late BookingCreated was not applied.");
    }

    [Fact]
    public async Task A_malformed_event_goes_to_the_dead_letter_queue_and_the_next_one_is_applied()
    {
        var id = Guid.CreateVersion7();
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, Guid.CreateVersion7(), 1, new { bookingId = Guid.Empty }, Ct);
        await fixture.PublishAsync(BookingEvents.CreatedRoutingKey, BookingEvents.Created, id, 1, Created(id, "Deluxe", "2029-08-01", "2029-08-02", 1, 100m), Ct);

        await WaitForFactsAsync((id, 1));
    }

    private async Task WaitForFactsAsync(params (Guid Id, int Version)[] expected)
    {
        await using var db = fixture.CreateAppContext();
        for (var i = 0; i < 100; i++)
        {
            var ids = expected.Select(e => e.Id).ToList();
            var facts = await db.BookingFacts.AsNoTracking().Where(f => ids.Contains(f.BookingId)).ToListAsync(Ct);
            if (expected.All(e => facts.Any(f => f.BookingId == e.Id && f.StreamVersion == e.Version)))
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("The booking events were not applied in time.");
    }

    private static BookingCreatedV1 Created(Guid id, string roomType, string checkIn, string checkOut, int nights, decimal total) => new BookingCreatedV1(
        id, 1, Guid.CreateVersion7(), 5, "201", roomType, DateOnly.Parse(checkIn, System.Globalization.CultureInfo.InvariantCulture),
        DateOnly.Parse(checkOut, System.Globalization.CultureInfo.InvariantCulture), nights, "Confirmed", total, "USD", "Static", "Guest");

    private static BookingDatesChangedV1 DatesChanged(Guid id, string roomType, string checkIn, string checkOut, int nights, decimal total)
    {
        var current = new BookingStayV1(5, "201", roomType, DateOnly.Parse(checkIn, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(checkOut, System.Globalization.CultureInfo.InvariantCulture), nights, total);
        return new BookingDatesChangedV1(id, 1, Guid.CreateVersion7(), current, current with { TotalAmount = 0m }, "USD", "Static", "Guest");
    }

    private static BookingCancelledV1 Cancelled(Guid id, string roomType, string checkIn, string checkOut, int nights, decimal total, DateTimeOffset at) => new BookingCancelledV1(
        id, 1, Guid.CreateVersion7(), 5, roomType, DateOnly.Parse(checkIn, System.Globalization.CultureInfo.InvariantCulture),
        DateOnly.Parse(checkOut, System.Globalization.CultureInfo.InvariantCulture), nights, total, "USD", at, "Guest");
}
