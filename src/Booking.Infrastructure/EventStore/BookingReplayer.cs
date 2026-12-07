using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.EventStore;

/// <summary>The fields of a <c>Bookings</c> row that its event stream must reproduce (ADR 0007 "replay equals state").</summary>
public sealed record BookingSnapshot(
    Guid Id,
    Guid GuestId,
    int RoomId,
    int HotelId,
    DateOnly CheckIn,
    DateOnly CheckOut,
    BookingStatus Status,
    decimal TotalAmount,
    PriceSource PriceSource,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static BookingSnapshot Of(BookingEntity booking)
    {
        ArgumentNullException.ThrowIfNull(booking);
        return new BookingSnapshot(
            booking.Id, booking.GuestId, booking.RoomId, booking.HotelId, booking.CheckIn, booking.CheckOut, booking.Status,
            booking.TotalAmount, booking.PriceSource, booking.CreatedAt, booking.UpdatedAt).AtStoragePrecision();
    }

    /// <summary>
    /// Timestamps truncated to PostgreSQL's microsecond precision: the event payload keeps .NET's 100 ns ticks while
    /// the <c>Bookings</c> row stores microseconds, so both sides are compared at the precision the row can hold.
    /// </summary>
    public BookingSnapshot AtStoragePrecision() => this with { CreatedAt = Micro(CreatedAt), UpdatedAt = Micro(UpdatedAt) };

    private static DateTimeOffset Micro(DateTimeOffset value) => value.AddTicks(-(value.Ticks % 10));
}

/// <summary>
/// Rebuilds a booking from its stream in <c>BookingEvents</c> (F-54, B-21: "a booking's history can be replayed").
/// The stream must start with <c>BookingCreated</c> or the migration's <c>BookingImported</c> baseline and have no gaps.
/// A baseline may start above version 1 (it continues the integration events published before F-54, ADR 0007): versions
/// below it never exist in the store, so a replay always starts at the first stored event, never at version 1.
/// </summary>
public static class BookingReplayer
{
    public static BookingSnapshot Fold(IReadOnlyList<StoredEvent> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.Count == 0)
        {
            throw new InvalidOperationException("An empty stream has no booking.");
        }

        BookingSnapshot? state = null;
        for (var i = 0; i < stream.Count; i++)
        {
            if (i > 0 && stream[i].StreamVersion != stream[i - 1].StreamVersion + 1)
            {
                throw new InvalidOperationException($"{stream[i].StreamId} has a gap before version {stream[i].StreamVersion}.");
            }

            state = Apply(state, StoredEventSerializer.Deserialize(stream[i]), stream[i]);
        }

        return state!.AtStoragePrecision();
    }

    /// <summary>Reads the stream of one booking, oldest first, and folds it; null when the booking has no events.</summary>
    public static async Task<BookingSnapshot?> ReplayAsync(BookingDbContext db, Guid bookingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stream = await db.BookingEvents.AsNoTracking()
            .Where(e => e.StreamId == BookingEvents.StreamId(bookingId))
            .OrderBy(e => e.StreamVersion)
            .ToListAsync(cancellationToken);
        return stream.Count == 0 ? null : Fold(stream);
    }

    private static BookingSnapshot Apply(BookingSnapshot? state, object payload, StoredEvent stored) => (state, payload) switch
    {
        (null, BookingCreated e) => new BookingSnapshot(
            e.BookingId, e.GuestId, e.RoomId, e.HotelId, e.CheckIn, e.CheckOut, BookingStatus.Confirmed, e.TotalAmount, e.PriceSource,
            e.OccurredAt, e.OccurredAt),
        (null, BookingImported e) => new BookingSnapshot(
            e.BookingId, e.GuestId, e.RoomId, e.HotelId, e.CheckIn, e.CheckOut, e.Status, e.TotalAmount, e.PriceSource, e.CreatedAt, e.UpdatedAt),
        ({ } s, BookingUpdated e) when e.BookingId == s.Id => s with
        {
            RoomId = e.Current.RoomId,
            HotelId = e.Current.HotelId,
            CheckIn = e.Current.CheckIn,
            CheckOut = e.Current.CheckOut,
            TotalAmount = e.Current.TotalAmount,
            PriceSource = e.Current.PriceSource,
            UpdatedAt = e.OccurredAt,
        },
        ({ } s, BookingCancelled e) when e.BookingId == s.Id => s with { Status = BookingStatus.Cancelled, UpdatedAt = e.OccurredAt },
        _ => throw new InvalidOperationException($"{stored.EventType} at {stored.StreamId} v{stored.StreamVersion} does not follow its stream."),
    };
}
