using Booking.Application.Abstractions;
using Booking.Domain.Bookings;
using Booking.Domain.Guests;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.IntegrationTests.Persistence;

/// <summary>Integrity rules the database guarantees on its own (services.md section 5, ADR 0005). Runs as booking_app.</summary>
[Collection(PostgresTestGroup.Name)]
public class ConstraintTests(PostgresFixture database)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Overlapping_stays_in_the_same_room_are_rejected()
    {
        await AddAsync(NewBooking(roomId: 1, Date(2030, 1, 10), Date(2030, 1, 13)));

        var error = await Should.ThrowAsync<DbUpdateException>(() =>
            AddAsync(NewBooking(roomId: 1, Date(2030, 1, 12), Date(2030, 1, 14))));

        SqlState(error).ShouldBe(PostgresErrorCodes.ExclusionViolation);
        new PersistenceErrorTranslator().Translate(error).ShouldBe(PersistenceErrors.RoomUnavailable);
    }

    [Fact]
    public async Task Checkout_day_is_free_for_the_next_guest()
    {
        await AddAsync(NewBooking(roomId: 2, Date(2030, 2, 10), Date(2030, 2, 13)));

        await AddAsync(NewBooking(roomId: 2, Date(2030, 2, 13), Date(2030, 2, 15)));
        await AddAsync(NewBooking(roomId: 2, Date(2030, 2, 8), Date(2030, 2, 10)));
    }

    [Fact]
    public async Task Same_dates_in_another_room_are_allowed()
    {
        await AddAsync(NewBooking(roomId: 3, Date(2030, 3, 10), Date(2030, 3, 13)));

        await AddAsync(NewBooking(roomId: 4, Date(2030, 3, 10), Date(2030, 3, 13)));
    }

    [Fact]
    public async Task Cancelled_booking_releases_its_nights()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = NewBooking(roomId: 5, Date(2030, 4, 10), Date(2030, 4, 13));
        await AddAsync(first);
        await using (var context = database.CreateAppContext())
        {
            // Cancel (F-15) is not in the domain yet; the status change is what the constraint predicate reads.
            await context.Database.ExecuteSqlAsync($"""UPDATE "Bookings" SET "Status" = 'Cancelled' WHERE "Id" = {first.Id}""", ct);
        }

        await AddAsync(NewBooking(roomId: 5, Date(2030, 4, 10), Date(2030, 4, 13)));
    }

    [Fact]
    public async Task Checkout_must_be_after_checkin()
    {
        await using var context = database.CreateAppContext();

        var error = await Should.ThrowAsync<PostgresException>(() => context.Database.ExecuteSqlAsync($"""
            INSERT INTO "Bookings" ("Id", "GuestId", "RoomId", "CheckIn", "CheckOut", "Status", "TotalAmount", "CreatedAt", "UpdatedAt")
            VALUES ({Guid.CreateVersion7()}, {SeedData.DemoGuest1Id}, 6, {Date(2030, 5, 10)}, {Date(2030, 5, 10)}, 'Confirmed', 0, {Now}, {Now})
            """, TestContext.Current.CancellationToken));

        error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
        error.ConstraintName.ShouldBe("CK_Bookings_Dates");
    }

    [Fact]
    public async Task Booking_needs_an_existing_room()
    {
        var error = await Should.ThrowAsync<DbUpdateException>(() =>
            AddAsync(NewBooking(roomId: 999, Date(2030, 6, 10), Date(2030, 6, 12))));

        SqlState(error).ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
        new PersistenceErrorTranslator().Translate(error).ShouldBe(PersistenceErrors.InvalidReference);
    }

    [Fact]
    public async Task Guest_email_is_unique()
    {
        var email = $"unique-{Guid.NewGuid():N}@grandhotel.example";
        await AddAsync(Guest.Register("Ada", "Test", email, "+1-202-555-0199"));

        var error = await Should.ThrowAsync<DbUpdateException>(() =>
            AddAsync(Guest.Register("Eve", "Test", email.ToUpperInvariant(), "+1-202-555-0198")));

        SqlState(error).ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task Concurrent_updates_of_a_booking_are_detected()
    {
        var ct = TestContext.Current.CancellationToken;
        var booking = NewBooking(roomId: 7, Date(2030, 7, 10), Date(2030, 7, 12));
        await AddAsync(booking);
        await using var first = database.CreateAppContext();
        await using var second = database.CreateAppContext();
        var firstCopy = await first.Bookings.SingleAsync(b => b.Id == booking.Id, ct);
        var secondCopy = await second.Bookings.SingleAsync(b => b.Id == booking.Id, ct);

        first.Entry(firstCopy).Property(b => b.UpdatedAt).CurrentValue = Now.AddMinutes(1);
        await first.SaveChangesAsync(ct);
        second.Entry(secondCopy).Property(b => b.UpdatedAt).CurrentValue = Now.AddMinutes(2);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(ct));
        first.Entry(firstCopy).Property<uint>(BookingConfiguration.ConcurrencyToken).CurrentValue.ShouldNotBe(0u);
    }

    private static DateOnly Date(int year, int month, int day) => new(year, month, day);

    private static BookingEntity NewBooking(int roomId, DateOnly checkIn, DateOnly checkOut) =>
        BookingEntity.Create(SeedData.DemoGuest1Id, roomId, StayPeriod.Create(checkIn, checkOut).Value, 100m * (checkOut.DayNumber - checkIn.DayNumber), Now);

    private async Task AddAsync(object entity)
    {
        await using var context = database.CreateAppContext();
        context.Add(entity);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static string? SqlState(DbUpdateException error) => (error.InnerException as PostgresException)?.SqlState;
}
