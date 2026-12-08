using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Pricing;
using Booking.Application.Rooms;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Application;

public class SearchAvailabilityTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);

    [Fact]
    public async Task Each_free_room_is_priced_for_the_stay()
    {
        var availability = new FakeAvailability(new Room(6, "204", RoomType.Deluxe), new Room(1, "101", RoomType.Standard));
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 13)), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Nights.ShouldBe(3);
        result.Value.Currency.ShouldBe("USD");
        result.Value.Rooms.ShouldBe([
            new AvailableRoom(6, "204", RoomType.Deluxe, 100m, 300m),
            new AvailableRoom(1, "101", RoomType.Standard, 100m, 300m),
        ]);
        availability.LastHotelId.ShouldBe(Room.DefaultHotelId);
        availability.LastStay!.Nights.ShouldBe(3);
    }

    [Fact]
    public async Task Each_room_type_is_quoted_once_however_many_rooms_are_free()
    {
        var availability = new FakeAvailability(
            new Room(1, "101", RoomType.Standard), new Room(2, "102", RoomType.Standard), new Room(11, "301", RoomType.Suite), new Room(12, "302", RoomType.Suite));
        var pricing = new FlatPricing(100m, "USD");
        await using var provider = Provider(availability, pricing);
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12)), TestContext.Current.CancellationToken);

        pricing.Calls.ShouldBe(2);
        result.Value.Rooms.Select(r => r.TotalPrice).ShouldBe([200m, 200m, 400m, 400m]);
    }

    [Fact]
    public async Task No_room_is_an_empty_result_in_the_default_currency()
    {
        await using var provider = Provider(new FakeAvailability(), new FlatPricing(80m, "EUR"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 11)), TestContext.Current.CancellationToken);

        result.Value.Rooms.ShouldBeEmpty();
        result.Value.Currency.ShouldBe("USD");
    }

    [Fact]
    public async Task Invalid_dates_never_reach_the_database()
    {
        var availability = new FakeAvailability();
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 10)), TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Code.ShouldBe(StayDateCodes.CheckOutAfterCheckIn);
        availability.LastStay.ShouldBeNull();
    }

    [Fact]
    public async Task Filters_narrow_the_priced_rooms_by_type_and_nightly_rate()
    {
        var availability = new FakeAvailability(
            new Room(1, "101", RoomType.Standard), new Room(6, "204", RoomType.Deluxe), new Room(11, "301", RoomType.Suite));
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();
        var stay = (CheckIn: new DateOnly(2027, 1, 10), CheckOut: new DateOnly(2027, 1, 12));

        async Task<IEnumerable<int>> Search(RoomFilter filter) =>
            (await Handler(scope).HandleAsync(new SearchAvailability(stay.CheckIn, stay.CheckOut, filter), TestContext.Current.CancellationToken))
            .Value.Rooms.Select(r => r.RoomId);

        (await Search(new RoomFilter(new HashSet<RoomType> { RoomType.Suite, RoomType.Standard }, null, null))).ShouldBe([1, 11]);
        (await Search(new RoomFilter(new HashSet<RoomType>(), 150m, null))).ShouldBe([11]);     // suites are 200 a night here
        (await Search(new RoomFilter(new HashSet<RoomType>(), null, 100m))).ShouldBe([1, 6]);   // inclusive
        (await Search(new RoomFilter(new HashSet<RoomType> { RoomType.Deluxe }, 150m, 300m))).ShouldBeEmpty();
        (await Search(RoomFilter.None)).ShouldBe([1, 6, 11]);
    }

    [Fact]
    public async Task Every_filter_set_of_a_stay_shares_one_cached_result()
    {
        var availability = new FakeAvailability(new Room(1, "101", RoomType.Standard), new Room(11, "301", RoomType.Suite));
        var cache = new CountingCache();
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"), cache);
        await using var scope = provider.CreateAsyncScope();
        var ct = TestContext.Current.CancellationToken;

        var suites = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), new RoomFilter(new HashSet<RoomType> { RoomType.Suite }, null, null)), ct);
        var cheap = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), new RoomFilter(new HashSet<RoomType>(), null, 100m)), ct);
        var all = await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12)), ct);

        cache.FactoryCalls.ShouldBe(1);
        cache.Stays.ShouldBe([(new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 12))]);
        suites.Value.Rooms.Select(r => r.RoomId).ShouldBe([11]);
        cheap.Value.Rooms.Select(r => r.RoomId).ShouldBe([1]);
        all.Value.Rooms.Count.ShouldBe(2); // filtering never changed the cached result
    }

    [Theory]
    [InlineData(-1, null, "minPrice")]
    [InlineData(null, 100_001, "maxPrice")]
    [InlineData(150, 90, "maxPrice")]
    public async Task Price_bounds_outside_the_range_or_crossed_are_rejected(int? min, int? max, string field)
    {
        var availability = new FakeAvailability();
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), new RoomFilter(new HashSet<RoomType>(), min, max)),
            TestContext.Current.CancellationToken);

        var error = result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem();
        error.Field.ShouldBe(field);
        error.Code.ShouldBe("invalid_value");
        availability.LastStay.ShouldBeNull();
    }

    [Fact]
    public async Task An_undefined_room_type_is_rejected()
    {
        await using var provider = Provider(new FakeAvailability(), new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), new RoomFilter(new HashSet<RoomType> { (RoomType)42 }, null, null)),
            TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Field.ShouldBe("roomType");
    }

    [Fact]
    public async Task F72_a_named_hotel_is_searched_priced_and_cached_as_that_hotel()
    {
        var availability = new FakeAvailability(new Room(16, "201", RoomType.Deluxe, hotelId: 2));
        var pricing = new FlatPricing(100m, "USD");
        var cache = new HotelRecordingCache();
        await using var provider = Provider(availability, pricing, cache);
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), HotelId: 2), TestContext.Current.CancellationToken);

        result.Value.Rooms.ShouldHaveSingleItem().RoomId.ShouldBe(16);
        availability.LastHotelId.ShouldBe(2);
        pricing.LastHotelId.ShouldBe(2);
        cache.LastHotelId.ShouldBe(2);
    }

    [Fact]
    public async Task F72_without_a_hotel_the_grand_hotel_is_searched()
    {
        var availability = new FakeAvailability();
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        await Handler(scope).HandleAsync(new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12)), TestContext.Current.CancellationToken);

        availability.LastHotelId.ShouldBe(1);
    }

    [Fact]
    public async Task F72_an_unknown_hotel_is_a_field_error_and_never_reaches_the_database()
    {
        var availability = new FakeAvailability();
        await using var provider = Provider(availability, new FlatPricing(100m, "USD"));
        await using var scope = provider.CreateAsyncScope();

        var result = await Handler(scope).HandleAsync(
            new SearchAvailability(new(2027, 1, 10), new(2027, 1, 12), HotelId: 3), TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Field.ShouldBe("hotelId"),
            e => e.Code.ShouldBe("unknown_hotel"));
        availability.LastHotelId.ShouldBeNull();
    }

    private static IQueryHandler<SearchAvailability, AvailabilityResult> Handler(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IQueryHandler<SearchAvailability, AvailabilityResult>>();

    private static ServiceProvider Provider(IAvailabilityQuery availability, IPricingProvider pricing, IAvailabilityCache? cache = null) =>
        new ServiceCollection()
            .AddApplication()
            .AddSingleton<IHotelClock>(new FixedHotelClock(Today))
            .AddSingleton<Booking.Application.Hotels.IHotelDirectory>(new FakeHotels())
            .AddSingleton(availability)
            .AddSingleton(pricing)
            .AddSingleton(cache ?? new PassThroughCache())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    private sealed class FakeAvailability(params Room[] rooms) : IAvailabilityQuery
    {
        public int? LastHotelId { get; private set; }

        public StayPeriod? LastStay { get; private set; }

        public Task<IReadOnlyList<Room>> FindAvailableRoomsAsync(int hotelId, StayPeriod stay, CancellationToken cancellationToken)
        {
            LastHotelId = hotelId;
            LastStay = stay;
            return Task.FromResult<IReadOnlyList<Room>>(rooms);
        }
    }

    /// <summary>One entry per stay, like the real cache key (whose filter segment is always the empty set).</summary>
    private sealed class CountingCache : IAvailabilityCache
    {
        private readonly Dictionary<(DateOnly, DateOnly), AvailabilityResult> _entries = [];

        public int FactoryCalls { get; private set; }

        public IEnumerable<(DateOnly, DateOnly)> Stays => _entries.Keys;

        public async ValueTask<AvailabilityResult> GetOrCreateAsync(
            int hotelId, StayPeriod stay, Func<CancellationToken, ValueTask<AvailabilityResult>> factory, CancellationToken cancellationToken)
        {
            var key = (stay.CheckIn, stay.CheckOut);
            if (!_entries.TryGetValue(key, out var result))
            {
                FactoryCalls++;
                result = await factory(cancellationToken);
                _entries[key] = result;
            }

            return result;
        }

        public Task InvalidateAsync(int hotelId, IReadOnlyCollection<StayPeriod> stays, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class HotelRecordingCache : IAvailabilityCache
    {
        public int? LastHotelId { get; private set; }

        public ValueTask<AvailabilityResult> GetOrCreateAsync(
            int hotelId, StayPeriod stay, Func<CancellationToken, ValueTask<AvailabilityResult>> factory, CancellationToken cancellationToken)
        {
            LastHotelId = hotelId;
            return factory(cancellationToken);
        }

        public Task InvalidateAsync(int hotelId, IReadOnlyCollection<StayPeriod> stays, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class PassThroughCache : IAvailabilityCache
    {
        public ValueTask<AvailabilityResult> GetOrCreateAsync(
            int hotelId, StayPeriod stay, Func<CancellationToken, ValueTask<AvailabilityResult>> factory, CancellationToken cancellationToken) =>
            factory(cancellationToken);

        public Task InvalidateAsync(int hotelId, IReadOnlyCollection<StayPeriod> stays, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FlatPricing(decimal rate, string currency) : IPricingProvider
    {
        private int _calls;

        public int Calls => _calls;

        public int? LastHotelId { get; private set; }

        public Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, Guid? guestId, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            LastHotelId = hotelId;
            var nightly = roomType == RoomType.Suite ? rate * 2 : rate;
            return Task.FromResult(new PriceQuote(nightly, nightly * stay.Nights, currency, PriceSource.PricingService));
        }
    }
}
