using System.Data;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.EventStore;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.ReadModels;

/// <summary>
/// F-55 (B-22, ADR 0007 "inline projections"): keeps <c>read.GuestBookingHistory</c> and <c>read.RoomNightOccupancy</c>
/// in step with the bookings changed by a save, in the same transaction, so every read is read-your-writes. The rows
/// come from <see cref="ReadModelRows.For"/>, the same function the rebuild applies to a replayed stream.
/// </summary>
internal static class ReadModelProjector
{
    public static async ValueTask ProjectAsync(
        DbContext context, IReadOnlyList<BookingEntity> bookings, bool sync, CancellationToken cancellationToken)
    {
        foreach (var booking in bookings)
        {
            var room = sync
                ? context.Set<Room>().Find(booking.RoomId)
                : await context.Set<Room>().FindAsync([booking.RoomId], cancellationToken);
            var (history, nights) = ReadModelRows.For(
                BookingSnapshot.Of(booking),
                room ?? throw new InvalidOperationException($"Room {booking.RoomId} of booking {booking.Id} does not exist."));
            var isNew = booking.DomainEvents[0] is BookingCreated;

            await UpsertHistoryAsync(context, history, isNew, sync, cancellationToken);
            await ReplaceNightsAsync(context, booking.Id, nights, isNew, sync, cancellationToken);
        }
    }

    private static async ValueTask UpsertHistoryAsync(
        DbContext context, GuestBookingHistory wanted, bool isNew, bool sync, CancellationToken cancellationToken)
    {
        var set = context.Set<GuestBookingHistory>();
        var current = isNew
            ? null
            : sync ? set.Find(wanted.BookingId) : await set.FindAsync([wanted.BookingId], cancellationToken);
        if (current is null)
        {
            set.Add(wanted);
            return;
        }

        context.Entry(current).CurrentValues.SetValues(wanted);
    }

    /// <summary>Removes the nights the booking no longer holds and adds the new ones; kept nights are not touched.</summary>
    private static async ValueTask ReplaceNightsAsync(
        DbContext context, Guid bookingId, IReadOnlyList<RoomNightOccupancy> wanted, bool isNew, bool sync,
        CancellationToken cancellationToken)
    {
        var set = context.Set<RoomNightOccupancy>();
        List<RoomNightOccupancy> current = [];
        if (!isNew)
        {
            var query = set.Where(o => o.BookingId == bookingId);
            current = sync ? query.ToList() : await query.ToListAsync(cancellationToken);
        }

        var keep = wanted.Select(Key).ToHashSet();
        var held = current.Select(Key).ToHashSet();
        set.RemoveRange(current.Where(o => !keep.Contains(Key(o))));
        set.AddRange(wanted.Where(o => !held.Contains(Key(o))));

        static (int, DateOnly) Key(RoomNightOccupancy o) => (o.RoomId, o.Night);
    }
}

/// <summary>The read-model rows of one booking state: its history row, and its nights unless it is cancelled.</summary>
public static class ReadModelRows
{
    public static (GuestBookingHistory History, IReadOnlyList<RoomNightOccupancy> Nights) For(BookingSnapshot booking, Room room)
    {
        ArgumentNullException.ThrowIfNull(booking);
        ArgumentNullException.ThrowIfNull(room);
        var nights = booking.CheckOut.DayNumber - booking.CheckIn.DayNumber;
        var history = new GuestBookingHistory
        {
            BookingId = booking.Id,
            GuestId = booking.GuestId,
            RoomId = booking.RoomId,
            HotelId = booking.HotelId,
            RoomNumber = room.RoomNumber,
            RoomType = room.RoomType,
            CheckIn = booking.CheckIn,
            CheckOut = booking.CheckOut,
            Nights = nights,
            Status = booking.Status,
            TotalAmount = booking.TotalAmount,
            CreatedAt = booking.CreatedAt,
            UpdatedAt = booking.UpdatedAt,
        };
        IReadOnlyList<RoomNightOccupancy> occupied = booking.Status == BookingStatus.Cancelled
            ? []
            : [.. Enumerable.Range(0, nights).Select(i => new RoomNightOccupancy
            {
                RoomId = booking.RoomId,
                Night = booking.CheckIn.AddDays(i),
                BookingId = booking.Id,
            })];
        return (history, occupied);
    }
}

/// <summary>What a rebuild found and wrote.</summary>
public sealed record ReadModelRebuildResult(int Streams, int HistoryRows, int OccupiedNights, IReadOnlyList<string> Drift);

/// <summary>
/// F-55 (ADR 0007 "Rebuild strategy"): replaces both read models with the rows replayed from <c>BookingEvents</c>.
/// Runs as the owner (<c>booking_migrator</c>; <c>booking_app</c> may not delete history rows) in one transaction
/// that holds an EXCLUSIVE lock on the event store and the read models: searches keep reading the old rows until
/// the commit, writers wait, so no change slips between the replay and the swap. Hotel scale replays in seconds;
/// a shadow-table swap is not needed yet. The history rows copy room numbers and types: a migration that changes
/// <c>Rooms</c> data must be followed by a rebuild, or <see cref="VerifyAsync"/> reports the old values as drift.
/// </summary>
public static class ReadModelRebuilder
{
    public static async Task<ReadModelRebuildResult> RebuildAsync(BookingDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Writers queue behind a waiting LOCK: give up after a few seconds instead of stalling bookings behind a long
        // transaction (55P03 lock_not_available; run the command again).
        await db.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '5s'", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""LOCK TABLE public."BookingEvents", read."GuestBookingHistory", read."RoomNightOccupancy" IN EXCLUSIVE MODE""",
            cancellationToken);

        var expected = await ExpectedAsync(db, cancellationToken);
        var drift = await DriftAsync(db, expected, cancellationToken);
        await db.Set<RoomNightOccupancy>().ExecuteDeleteAsync(cancellationToken);
        await db.Set<GuestBookingHistory>().ExecuteDeleteAsync(cancellationToken);
        // Rows tracked from earlier work in this context are gone now; only the replayed rows are written.
        db.ChangeTracker.Clear();
        db.AddRange(expected.History);
        db.AddRange(expected.Nights);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return new ReadModelRebuildResult(expected.History.Count, expected.History.Count, expected.Nights.Count, drift);
    }

    /// <summary>Differences between the stored read models and a replay of the event store; empty when in step.</summary>
    public static async Task<IReadOnlyList<string>> VerifyAsync(BookingDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        // One snapshot for the events and both read models, so a booking committed meanwhile is not reported as drift.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlAsync($"SET TRANSACTION READ ONLY", cancellationToken);
        var drift = await DriftAsync(db, await ExpectedAsync(db, cancellationToken), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return drift;
    }

    private static async Task<(List<GuestBookingHistory> History, List<RoomNightOccupancy> Nights)> ExpectedAsync(
        BookingDbContext db, CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking().ToDictionaryAsync(r => r.Id, cancellationToken);
        var history = new List<GuestBookingHistory>();
        var nights = new List<RoomNightOccupancy>();
        var stream = new List<StoredEvent>();
        // Booking streams only: guest streams (GuestErased, F-62) have no read-model rows.
        var events = db.BookingEvents.AsNoTracking()
            .Where(e => e.StreamId.StartsWith(BookingEvents.StreamPrefix))
            .OrderBy(e => e.StreamId).ThenBy(e => e.StreamVersion)
            .AsAsyncEnumerable();
        await foreach (var stored in events.WithCancellation(cancellationToken))
        {
            if (stream.Count > 0 && stream[0].StreamId != stored.StreamId)
            {
                Add(stream);
                stream.Clear();
            }

            stream.Add(stored);
        }

        if (stream.Count > 0)
        {
            Add(stream);
        }

        return (history, nights);

        void Add(List<StoredEvent> events)
        {
            var booking = BookingReplayer.Fold(events);
            var (row, occupied) = ReadModelRows.For(booking, rooms[booking.RoomId]);
            history.Add(row);
            nights.AddRange(occupied);
        }
    }

    private static async Task<IReadOnlyList<string>> DriftAsync(
        BookingDbContext db, (List<GuestBookingHistory> History, List<RoomNightOccupancy> Nights) expected,
        CancellationToken cancellationToken)
    {
        var drift = new List<string>();
        var storedHistory = await db.Set<GuestBookingHistory>().AsNoTracking().ToDictionaryAsync(h => h.BookingId, cancellationToken);
        foreach (var row in expected.History)
        {
            if (!storedHistory.Remove(row.BookingId, out var stored))
            {
                drift.Add($"history {row.BookingId}: missing");
            }
            else if (!HistoryKey(stored).Equals(HistoryKey(row)))
            {
                drift.Add($"history {row.BookingId}: differs");
            }
        }

        drift.AddRange(storedHistory.Keys.Select(id => $"history {id}: no event stream"));

        var storedNights = (await db.Set<RoomNightOccupancy>().AsNoTracking().ToListAsync(cancellationToken))
            .Select(o => (o.RoomId, o.Night, o.BookingId)).ToHashSet();
        var wantedNights = expected.Nights.Select(o => (o.RoomId, o.Night, o.BookingId)).ToHashSet();
        drift.AddRange(wantedNights.Except(storedNights).Select(n => $"night {n.RoomId}/{n.Night:yyyy-MM-dd}: missing for {n.BookingId}"));
        drift.AddRange(storedNights.Except(wantedNights).Select(n => $"night {n.RoomId}/{n.Night:yyyy-MM-dd}: not in the events ({n.BookingId})"));
        return drift;

        // Timestamps at storage precision, as the replay compares them (F-54).
        static object HistoryKey(GuestBookingHistory h) => (
            h.GuestId, h.RoomId, h.HotelId, h.RoomNumber, h.RoomType, h.CheckIn, h.CheckOut, h.Nights, h.Status, h.TotalAmount,
            h.CreatedAt.UtcTicks / 10, h.UpdatedAt.UtcTicks / 10);
    }
}
