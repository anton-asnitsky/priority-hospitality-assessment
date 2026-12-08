using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Guests;
using Booking.Application.Preferences;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Common;
using Booking.Domain.Guests;
using Booking.Domain.Preferences;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Application;

/// <summary>F-62 (ADR 0015): export and erasure are the guest's own or an Admin's; erasure is confirmed and idempotent.</summary>
public class GuestPrivacyTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private readonly FakeGuests _guests = new();
    private readonly FakePreferences _preferences = new();

    [Fact]
    public async Task A_guest_erases_themself_once()
    {
        var guest = _guests.Add();

        var first = await HandleAsync<EraseGuest, bool>(Self(guest), new EraseGuest(guest.Id, "ERASE"));
        var second = await HandleAsync<EraseGuest, bool>(Self(guest), new EraseGuest(guest.Id, "ERASE"));

        first.Value.ShouldBeTrue();
        second.Value.ShouldBeFalse();
        guest.IsErased.ShouldBeTrue();
        guest.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<GuestErased>().RequestedByRole.ShouldBe("Guest");
        _guests.Tombstones.ShouldBe([guest.Id]);
        _guests.Saves.ShouldBe(1);
        _guests.Commits.ShouldBe(1);
        _guests.Marked.ShouldBe([guest.Id]);
    }

    [Fact]
    public async Task Erasure_deletes_the_preferences_and_the_export_carries_them_before()
    {
        var guest = _guests.Add();
        var saved = GuestPreferences.Create(guest.Id);
        saved.Replace(null, FloorPreference.Low, null, [DietaryRestriction.Kosher], dietaryConsent: true, DateTimeOffset.UnixEpoch);
        _preferences.Add(saved);

        var export = await HandleAsync<ExportGuest, GuestExport>(Self(guest), new ExportGuest(guest.Id));
        await HandleAsync<EraseGuest, bool>(Self(guest), new EraseGuest(guest.Id, "ERASE"));

        export.Value.Preferences.ShouldNotBeNull().DietaryRestrictions.ShouldBe([DietaryRestriction.Kosher]);
        _preferences.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_admin_erases_any_guest()
    {
        var guest = _guests.Add();

        (await HandleAsync<EraseGuest, bool>(new FakeUser(UserRole.Admin, null), new EraseGuest(guest.Id, "ERASE"))).Value.ShouldBeTrue();

        guest.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<GuestErased>().RequestedByRole.ShouldBe("Admin");
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Guest)]
    public async Task Staff_and_other_guests_may_not_erase_or_export(UserRole role)
    {
        var guest = _guests.Add();
        var user = new FakeUser(role, role == UserRole.Guest ? Guid.CreateVersion7() : null);

        var erase = await HandleAsync<EraseGuest, bool>(user, new EraseGuest(guest.Id, "ERASE"));
        var export = await HandleAsync<ExportGuest, GuestExport>(user, new ExportGuest(guest.Id));

        erase.Error.ShouldBe(GuestErrors.Forbidden);
        export.Error.ShouldBe(GuestErrors.Forbidden);
        guest.IsErased.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("erase")]
    [InlineData("ERASE ")]
    public async Task Erasure_needs_the_exact_confirmation(string? confirm)
    {
        var guest = _guests.Add();

        var result = await HandleAsync<EraseGuest, bool>(Self(guest), new EraseGuest(guest.Id, confirm));

        result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Field.ShouldBe("confirm");
        guest.IsErased.ShouldBeFalse();
    }

    [Fact]
    public async Task A_current_or_upcoming_booking_blocks_erasure()
    {
        var guest = _guests.Add();
        _guests.Active.Add(guest.Id);

        var result = await HandleAsync<EraseGuest, bool>(Self(guest), new EraseGuest(guest.Id, "ERASE"));

        result.Error.ShouldBe(GuestErrors.ActiveBookings);
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        _guests.Saves.ShouldBe(0);
        _guests.Commits.ShouldBe(0);
    }

    [Fact]
    public async Task An_unknown_guest_is_not_found_for_an_admin()
    {
        var admin = new FakeUser(UserRole.Admin, null);

        (await HandleAsync<EraseGuest, bool>(admin, new EraseGuest(Guid.CreateVersion7(), "ERASE"))).Error.ShouldBe(GuestErrors.GuestNotFound);
        (await HandleAsync<ExportGuest, GuestExport>(admin, new ExportGuest(Guid.CreateVersion7()))).Error.ShouldBe(GuestErrors.GuestNotFound);
    }

    [Fact]
    public async Task The_export_is_schema_version_1_with_bookings_and_activity()
    {
        var guest = _guests.Add();

        var export = (await HandleAsync<ExportGuest, GuestExport>(Self(guest), new ExportGuest(guest.Id))).Value;

        export.SchemaVersion.ShouldBe("1");
        export.ExportedAt.ShouldBe(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        export.Guest.Email.ShouldBe(guest.Email);
        export.Preferences.ShouldBeNull();
        export.Loyalty.ShouldBeNull();
        export.Activity.ShouldHaveSingleItem().ActorRole.ShouldBe("Guest");
    }

    [Fact]
    public async Task The_contact_of_an_erased_guest_is_gone()
    {
        var contacts = new FakeContacts(new GuestContactDto(Guid.CreateVersion7(), "erased@invalid.local", "Erased") { Erased = true });

        var result = await ContactAsync(contacts);

        result.Error.ShouldBe(GuestErrors.GuestErased);
        result.Error.Type.ShouldBe(ErrorType.Gone);
    }

    private static FakeUser Self(Guest guest) => new(UserRole.Guest, guest.Id);

    private async Task<Result<TResult>> HandleAsync<TRequest, TResult>(ICurrentUser user, TRequest request)
        where TRequest : notnull
    {
        await using var provider = new ServiceCollection()
            .AddApplication()
            .AddSingleton<IHotelClock>(new FixedHotelClock(Today))
            .AddSingleton(user)
            .AddSingleton<IGuestRepository>(_guests)
            .AddSingleton<IErasedGuests>(_guests)
            .AddSingleton<IGuestExportQuery>(_guests)
            .AddSingleton<IUnitOfWork>(_guests)
            .AddSingleton<IGuestPreferencesRepository>(_preferences)
            .AddSingleton<IGuestPreferencesQuery>(_preferences)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        return services.GetService<ICommandHandler<TRequest, TResult>>() is { } command
            ? await command.HandleAsync(request, TestContext.Current.CancellationToken)
            : await services.GetRequiredService<IQueryHandler<TRequest, TResult>>().HandleAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<Result<GuestContactDto>> ContactAsync(IGuestContactQuery contacts)
    {
        await using var provider = new ServiceCollection().AddApplication().AddSingleton(contacts).BuildServiceProvider();
        return await provider.GetRequiredService<IQueryHandler<GetGuestContact, GuestContactDto>>()
            .HandleAsync(new GetGuestContact(Guid.CreateVersion7()), TestContext.Current.CancellationToken);
    }

    private sealed class FakeContacts(GuestContactDto contact) : IGuestContactQuery
    {
        public Task<GuestContactDto?> FindAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult<GuestContactDto?>(contact);
    }

    private sealed class FakeGuests : IGuestRepository, IErasedGuests, IGuestExportQuery, IUnitOfWork
    {
        private readonly Dictionary<Guid, Guest> _guests = [];

        public HashSet<Guid> Active { get; } = [];

        public List<Guid> Tombstones { get; } = [];

        public List<Guid> Marked { get; } = [];

        public int Saves { get; private set; }

        public int Commits { get; private set; }

        public Task<IGuestErasureScope> BeginErasureAsync(Guid guestId, CancellationToken cancellationToken) =>
            Task.FromResult<IGuestErasureScope>(new Scope(this));

        public Guest Add()
        {
            var guest = Guest.Register("Ada", "Lovelace", "ada@example.com", "+1-202-555-0100");
            _guests[guest.Id] = guest;
            return guest;
        }

        public Task<Guest?> FindAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult(_guests.GetValueOrDefault(guestId));

        public Task<bool> HasActiveBookingsAsync(Guid guestId, DateOnly today, CancellationToken cancellationToken) =>
            Task.FromResult(Active.Contains(guestId));

        public void AddTombstone(Guid guestId, DateTimeOffset erasedAt) => Tombstones.Add(guestId);

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            Saves++;
            return Task.CompletedTask;
        }

        public Task<bool> IsErasedAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult(Marked.Contains(guestId));

        public void MarkErased(Guid guestId) => Marked.Add(guestId);

        private sealed class Scope(FakeGuests owner) : IGuestErasureScope
        {
            public Task CommitAsync(CancellationToken cancellationToken)
            {
                owner.Commits++;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        public Task<GuestExportProfile?> FindGuestAsync(Guid guestId, CancellationToken cancellationToken) =>
            Task.FromResult(_guests.GetValueOrDefault(guestId) is { } g
                ? new GuestExportProfile(g.Id, g.FirstName, g.LastName, g.Email, g.Phone, g.ErasedAt)
                : null);

        public Task<IReadOnlyList<BookingDto>> FindBookingsAsync(Guid guestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BookingDto>>([]);

        public Task<IReadOnlyList<GuestActivity>> FindActivityAsync(Guid guestId, IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GuestActivity>>([new GuestActivity("BookingCreated", "Booking", Guid.CreateVersion7().ToString(), DateTimeOffset.UnixEpoch, "Guest")]);
    }
}
