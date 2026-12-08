using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Guests;
using Booking.Application.Preferences;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Common;
using Booking.Domain.Guests;
using Booking.Domain.Preferences;
using Booking.Domain.Rooms;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Application;

/// <summary>
/// F-70 (B-08, ADR 0014): the guest reads and writes their preferences; Staff (guest with a booking) and Admins read;
/// dietary restrictions are coded values kept only with consent (T-20, RR-14).
/// </summary>
public class GuestPreferencesTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private readonly FakePreferences _store = new();

    [Fact]
    public async Task A_guest_saves_and_reads_their_preferences()
    {
        var guest = _store.AddGuest();

        var saved = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), Update(guest.Id, [DietaryRestriction.NutAllergy, DietaryRestriction.Vegetarian], consent: true));
        var read = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(Self(guest), new GetGuestPreferences(guest.Id));

        saved.IsSuccess.ShouldBeTrue();
        read.Value.RoomType.ShouldBe(RoomType.Suite);
        read.Value.Floor.ShouldBe(FloorPreference.High);
        read.Value.BedType.ShouldBe(BedType.King);
        // Distinct codes in enum order, whatever order was sent.
        read.Value.DietaryRestrictions.ShouldBe([DietaryRestriction.Vegetarian, DietaryRestriction.NutAllergy]);
        read.Value.DietaryConsentAt.ShouldNotBeNull();
        _store.Saves.ShouldBe(1);
        _store.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task A_guest_with_nothing_saved_reads_empty_preferences()
    {
        var guest = _store.AddGuest();

        var read = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(Self(guest), new GetGuestPreferences(guest.Id));

        read.Value.ShouldBe(GuestPreferencesDto.Empty(guest.Id), new PreferencesComparer());
        read.Value.UpdatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Saving_nothing_removes_the_row()
    {
        var guest = _store.AddGuest();
        await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(Self(guest), Update(guest.Id, [], consent: false));

        var cleared = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), new UpdateGuestPreferences(guest.Id, null, null, null, [], DietaryConsent: false));

        cleared.Value.UpdatedAt.ShouldBeNull();
        _store.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Dietary_restrictions_need_consent()
    {
        var guest = _store.AddGuest();

        var result = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), Update(guest.Id, [DietaryRestriction.Halal], consent: false));

        var error = result.Error.ShouldBeOfType<ValidationError>();
        error.Errors.ShouldHaveSingleItem().Code.ShouldBe(PreferencesErrors.ConsentRequiredCode);
        _store.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Too_many_codes_are_refused()
    {
        var guest = _store.AddGuest();
        var codes = Enumerable.Repeat(DietaryRestriction.Vegan, GuestPreferences.MaxDietaryRestrictions + 1).ToArray();

        var result = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(Self(guest), Update(guest.Id, codes, consent: true));

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldAllBe(e => e.Field == "dietaryRestrictions");
    }

    [Fact]
    public async Task Unknown_or_repeated_codes_are_refused()
    {
        var guest = _store.AddGuest();

        var unknown = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), Update(guest.Id, [(DietaryRestriction)42], consent: true));
        var repeated = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), Update(guest.Id, [DietaryRestriction.Vegan, DietaryRestriction.Vegan], consent: true));
        var floor = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            Self(guest), new UpdateGuestPreferences(guest.Id, null, (FloorPreference)9, null, [], false));

        foreach (var result in new[] { unknown, repeated, floor })
        {
            result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldAllBe(e => e.Code == "invalid_value");
        }

        _store.Rows.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Admin)]
    public async Task Only_the_guest_writes_their_preferences(UserRole role)
    {
        var guest = _store.AddGuest();

        var result = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(new FakeUser(role, null), Update(guest.Id, [], false));
        var otherGuest = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(
            new FakeUser(UserRole.Guest, Guid.CreateVersion7()), Update(guest.Id, [], false));

        result.Error.ShouldBe(GuestErrors.Forbidden);
        otherGuest.Error.ShouldBe(GuestErrors.Forbidden);
        _store.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_guest_cannot_read_and_learns_nothing_about_the_id()
    {
        var guest = _store.AddGuest();
        var other = new FakeUser(UserRole.Guest, Guid.CreateVersion7());

        var existing = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(other, new GetGuestPreferences(guest.Id));
        var unknown = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(other, new GetGuestPreferences(Guid.CreateVersion7()));

        existing.Error.ShouldBe(GuestErrors.Forbidden);
        unknown.Error.ShouldBe(GuestErrors.Forbidden);
    }

    [Fact]
    public async Task Staff_read_only_for_a_guest_with_a_recent_stay_and_admins_always()
    {
        var withBooking = _store.AddGuest();
        var withoutBooking = _store.AddGuest();
        _store.WithBookings.Add(withBooking.Id);
        var staff = new FakeUser(UserRole.Staff, null);
        var admin = new FakeUser(UserRole.Admin, null);

        var saved = GuestPreferences.Create(withBooking.Id);
        saved.Replace(null, null, null, [DietaryRestriction.Vegan], dietaryConsent: true, DateTimeOffset.UnixEpoch);
        _store.Add(saved);

        var read = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(staff, new GetGuestPreferences(withBooking.Id));
        read.Value.DietaryRestrictions.ShouldBe([DietaryRestriction.Vegan]);
        // API3: Staff and Admins do not get the consent time.
        read.Value.DietaryConsentAt.ShouldBeNull();
        _store.LastCheckOutFrom.ShouldBe(Today.AddDays(-GetGuestPreferences.StaffWindowDays));
        (await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(staff, new GetGuestPreferences(withoutBooking.Id))).Error.ShouldBe(GuestErrors.Forbidden);
        // Unknown is the same 403 for Staff: no existence oracle.
        (await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(staff, new GetGuestPreferences(Guid.CreateVersion7()))).Error.ShouldBe(GuestErrors.Forbidden);
        (await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(admin, new GetGuestPreferences(withoutBooking.Id))).IsSuccess.ShouldBeTrue();
        (await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(admin, new GetGuestPreferences(Guid.CreateVersion7()))).Error.ShouldBe(GuestErrors.GuestNotFound);
    }

    [Fact]
    public async Task F72_staff_read_only_for_a_stay_at_one_of_their_hotels()
    {
        var guest = _store.AddGuest();
        _store.WithBookings.Add(guest.Id);
        _store.StayHotelId = 2;

        var hotel1 = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(new FakeUser(UserRole.Staff, null), new GetGuestPreferences(guest.Id));
        var hotel2 = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(new FakeUser(UserRole.Staff, null, Hotels: [2]), new GetGuestPreferences(guest.Id));
        var none = await HandleAsync<GetGuestPreferences, GuestPreferencesDto>(new FakeUser(UserRole.Staff, null, Hotels: []), new GetGuestPreferences(guest.Id));

        hotel1.Error.ShouldBe(GuestErrors.Forbidden);
        hotel2.IsSuccess.ShouldBeTrue();
        _store.LastHotelIds.ShouldBe([2]);
        none.Error.ShouldBe(GuestErrors.Forbidden);
    }

    [Fact]
    public async Task An_erased_guest_cannot_save()
    {
        var guest = _store.AddGuest();
        guest.Erase(DateTimeOffset.UnixEpoch, "Admin");

        var result = await HandleAsync<UpdateGuestPreferences, GuestPreferencesDto>(Self(guest), Update(guest.Id, [], false));

        result.Error.ShouldBe(GuestErrors.GuestErased);
        _store.Rows.ShouldBeEmpty();
    }

    private static FakeUser Self(Guest guest) => new(UserRole.Guest, guest.Id);

    private static UpdateGuestPreferences Update(Guid guestId, DietaryRestriction[] dietary, bool consent) =>
        new(guestId, RoomType.Suite, FloorPreference.High, BedType.King, dietary, consent);

    private async Task<Result<TResult>> HandleAsync<TRequest, TResult>(ICurrentUser user, TRequest request)
        where TRequest : notnull
    {
        await using var provider = new ServiceCollection()
            .AddApplication()
            .AddSingleton<IHotelClock>(new FixedHotelClock(Today))
            .AddSingleton(user)
            .AddSingleton<IGuestRepository>(_store)
            .AddSingleton<IGuestPreferencesRepository>(_store)
            .AddSingleton<IGuestPreferencesQuery>(_store)
            .AddSingleton<IReferenceData>(_store)
            .AddSingleton<IUnitOfWork>(_store)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        return request switch
        {
            UpdateGuestPreferences command => (Result<TResult>)(object)await services
                .GetRequiredService<ICommandHandler<UpdateGuestPreferences, GuestPreferencesDto>>()
                .HandleAsync(command, TestContext.Current.CancellationToken),
            GetGuestPreferences query => (Result<TResult>)(object)await services
                .GetRequiredService<IQueryHandler<GetGuestPreferences, GuestPreferencesDto>>()
                .HandleAsync(query, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
    }

    private sealed class PreferencesComparer : IEqualityComparer<GuestPreferencesDto>
    {
        public bool Equals(GuestPreferencesDto? x, GuestPreferencesDto? y) =>
            x is not null && y is not null && x with { DietaryRestrictions = [] } == y with { DietaryRestrictions = [] }
            && x.DietaryRestrictions.SequenceEqual(y.DietaryRestrictions);

        public int GetHashCode(GuestPreferencesDto obj) => obj.GuestId.GetHashCode();
    }
}

/// <summary>In-memory preferences module ports, also used by the erasure and export tests (F-62 + F-70).</summary>
internal sealed class FakePreferences : IGuestRepository, IGuestPreferencesRepository, IGuestPreferencesQuery, IReferenceData, IUnitOfWork
{
    private readonly Dictionary<Guid, Guest> _guests = [];

    public Dictionary<Guid, GuestPreferences> Rows { get; } = [];

    public HashSet<Guid> WithBookings { get; } = [];

    public int Saves { get; private set; }

    public int Commits { get; private set; }

    public Guest AddGuest()
    {
        var guest = Guest.Register("Ada", "Lovelace", "ada@example.com", "+1-202-555-0100");
        _guests[guest.Id] = guest;
        return guest;
    }

    public Task<IGuestLockScope> BeginChangeAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult<IGuestLockScope>(new Scope(this));

    Task<GuestPreferences?> IGuestPreferencesRepository.FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.GetValueOrDefault(guestId));

    public void Add(GuestPreferences preferences) => Rows.Add(preferences.GuestId, preferences);

    public void Remove(GuestPreferences preferences) => Rows.Remove(preferences.GuestId);

    Task<GuestPreferencesDto?> IGuestPreferencesQuery.FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.GetValueOrDefault(guestId) is { } row ? GuestPreferencesDto.From(row) : null);

    public DateOnly? LastCheckOutFrom { get; private set; }

    public IReadOnlyCollection<int>? LastHotelIds { get; private set; }

    /// <summary>F-72: the hotel of the guests' stays (every stay is at the Grand Hotel unless set).</summary>
    public int StayHotelId { get; set; } = 1;

    public Task<bool> GuestHasStaySinceAsync(Guid guestId, DateOnly checkOutFrom, IReadOnlyCollection<int> hotelIds, CancellationToken cancellationToken)
    {
        LastCheckOutFrom = checkOutFrom;
        LastHotelIds = hotelIds;
        return Task.FromResult(WithBookings.Contains(guestId) && hotelIds.Contains(StayHotelId));
    }

    public Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken) => Task.FromResult<Room?>(null);

    public Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult(_guests.ContainsKey(guestId));

    Task<Guest?> IGuestRepository.FindAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult(_guests.GetValueOrDefault(guestId));

    public Task<IGuestErasureScope> BeginErasureAsync(Guid guestId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> HasActiveBookingsAsync(Guid guestId, DateOnly today, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void AddTombstone(Guid guestId, DateTimeOffset erasedAt) => throw new NotSupportedException();

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }

    private sealed class Scope(FakePreferences owner) : IGuestLockScope
    {
        public Task CommitAsync(CancellationToken cancellationToken)
        {
            owner.Commits++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
