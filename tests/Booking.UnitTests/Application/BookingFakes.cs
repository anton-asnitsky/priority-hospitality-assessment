using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Pricing;
using Booking.Application.Security;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.UnitTests.Application;

/// <summary>Runs a booking use case through the real DI wiring (validation decorator included) with fakes behind the ports.</summary>
internal static class BookingHarness
{
    public static Task<Result<BookingDto>> HandleAsync<TCommand>(FakeBookingStore store, ICurrentUser user, DateOnly today, TCommand request)
        where TCommand : notnull =>
        HandleAsync<TCommand, BookingDto>(store, user, today, request);

    public static async Task<Result<TResult>> HandleAsync<TCommand, TResult>(FakeBookingStore store, ICurrentUser user, DateOnly today, TCommand request)
        where TCommand : notnull
    {
        await using var provider = new ServiceCollection()
            .AddApplication()
            .AddSingleton<IHotelClock>(new FixedHotelClock(today))
            .AddSingleton<Booking.Application.Hotels.IHotelDirectory>(new FakeHotels())
            .AddSingleton(user)
            .AddSingleton<IPricingProvider>(new FlatPricing())
            .AddSingleton<IBookingRepository>(store)
            .AddSingleton<IReferenceData>(store)
            .AddSingleton<IUnitOfWork>(store)
            .AddSingleton<IGuestBookingsQuery>(store)
            .AddSingleton<IIdempotencyStore>(store)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        return services.GetService<ICommandHandler<TCommand, TResult>>() is { } command
            ? await command.HandleAsync(request, TestContext.Current.CancellationToken)
            : await services.GetRequiredService<IQueryHandler<TCommand, TResult>>().HandleAsync(request, TestContext.Current.CancellationToken);
    }
}

/// <summary>A signed-in caller; Staff work at the Grand Hotel unless <paramref name="Hotels"/> says otherwise (F-72).</summary>
internal sealed record FakeUser(UserRole? Role, Guid? GuestId, IReadOnlyList<int>? Hotels = null) : ICurrentUser
{
    public bool IsAuthenticated => true;

    public IReadOnlyList<int> HotelIds => Hotels ?? (Role == UserRole.Staff ? [1] : []);

    public Guid? UserId { get; } = Guid.CreateVersion7();
}

/// <summary>$100 per night in every room type, as quoted by pricing-api (so tests see the source is carried through).</summary>
internal sealed class FlatPricing : IPricingProvider
{
    public Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, Guid? guestId, CancellationToken cancellationToken) =>
        Task.FromResult(new PriceQuote(100m, 100m * stay.Nights, "USD", PriceSource.PricingService));
}

/// <summary>
/// Rooms 6 (Deluxe, "202"), 7 (Deluxe, "203") and 12 (Suite, in maintenance) of the Grand Hotel, and room 16 (Deluxe,
/// "201") of the Red Sea Resort (F-72); the given guests exist.
/// </summary>
internal sealed class FakeBookingStore(params Guid[] guests) : IBookingRepository, IReferenceData, IUnitOfWork, IGuestBookingsQuery, IIdempotencyStore
{
    private readonly Dictionary<int, Room> _rooms = new()
    {
        [6] = new Room(6, "202", RoomType.Deluxe),
        [7] = new Room(7, "203", RoomType.Deluxe),
        [12] = new Room(12, "304", RoomType.Suite, RoomStatus.Maintenance),
        [16] = new Room(16, "201", RoomType.Deluxe, hotelId: 2),
    };

    public List<BookingEntity> Added { get; } = [];

    public int Saves { get; private set; }

    public void Add(BookingEntity booking) => Added.Add(booking);

    public Task<BookingEntity?> FindAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(Added.SingleOrDefault(b => b.Id == bookingId));

    public Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken) =>
        Task.FromResult(_rooms.GetValueOrDefault(roomId));

    public Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult(guests.Contains(guestId));

    /// <summary>The last list query, to check the paging arithmetic.</summary>
    public (Guid GuestId, BookingStatus? Status, int Skip, int Take)? LastQuery { get; private set; }

    /// <summary>The hotels of the last list query (null: every hotel).</summary>
    public IReadOnlyCollection<int>? LastHotelIds { get; private set; }

    public Task<(IReadOnlyList<BookingDto> Items, int TotalCount)> FindAsync(
        Guid guestId, BookingStatus? status, IReadOnlyCollection<int>? hotelIds, int skip, int take, CancellationToken cancellationToken)
    {
        LastQuery = (guestId, status, skip, take);
        LastHotelIds = hotelIds;
        var matching = Added.Where(b => b.GuestId == guestId && (status is null || b.Status == status) && (hotelIds is null || hotelIds.Contains(b.HotelId)))
            .OrderByDescending(b => b.CheckIn).ThenByDescending(b => b.Id).ToList();
        IReadOnlyList<BookingDto> page = [.. matching.Skip(skip).Take(take).Select(b => BookingDto.From(b, _rooms[b.RoomId]))];
        return Task.FromResult((page, matching.Count));
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        foreach (var (entry, value) in _pendingKeys)
        {
            Keys[entry] = value;
        }

        _pendingKeys.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Committed idempotency keys; <see cref="Remember"/> commits with the next save, like the real store.</summary>
    public Dictionary<(Guid UserId, Guid Key), IdempotentBooking> Keys { get; } = [];

    private readonly Dictionary<(Guid UserId, Guid Key), IdempotentBooking> _pendingKeys = [];

    public Task<IdempotentBooking?> FindAsync(Guid userId, Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(Keys.GetValueOrDefault((userId, key)));

    public void Remember(Guid userId, Guid key, string requestHash, BookingDto booking) =>
        _pendingKeys[(userId, key)] = new IdempotentBooking(requestHash, booking);
}
