using System.Text.Json;
using Booking.Application.Bookings;
using Booking.Application.Guests;
using Booking.Contracts;
using Booking.Domain.Guests;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.ReadModels;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Guests;

/// <summary><see cref="IGuestExportQuery"/>: guest row, guest history read model (F-55) and the event store (F-54).</summary>
internal sealed class GuestExportQuery(BookingDbContext db) : IGuestExportQuery
{
    /// <summary>Who acted when the metadata names no role (migration baselines, tools).</summary>
    public const string SystemActor = "System";

    private static readonly HashSet<string> KnownRoles = new(StringComparer.Ordinal) { "Guest", "Staff", "Admin" };

    public Task<GuestExportProfile?> FindGuestAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.AsNoTracking()
            .Where(g => g.Id == guestId)
            .Select(g => new GuestExportProfile(g.Id, g.FirstName, g.LastName, g.Email, g.Phone, g.ErasedAt))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<BookingDto>> FindBookingsAsync(Guid guestId, CancellationToken cancellationToken) =>
        await db.Set<GuestBookingHistory>().AsNoTracking()
            .Where(h => h.GuestId == guestId)
            .OrderByDescending(h => h.CheckIn)
            .ThenByDescending(h => h.BookingId)
            .Select(h => new BookingDto(
                h.BookingId, h.GuestId, h.RoomId, h.RoomNumber, h.RoomType, h.CheckIn, h.CheckOut, h.Nights, h.Status,
                h.TotalAmount, BookingDto.DefaultCurrency, h.CreatedAt, h.UpdatedAt, h.HotelId))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<GuestActivity>> FindActivityAsync(
        Guid guestId, IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken)
    {
        var streams = bookingIds.Select(BookingEvents.StreamId).Append(GuestEvents.StreamId(guestId)).ToList();
        var events = await db.BookingEvents.AsNoTracking()
            .Where(e => streams.Contains(e.StreamId))
            .OrderBy(e => e.GlobalPosition)
            .Select(e => new { e.StreamId, e.EventType, e.Metadata, e.OccurredAt })
            .ToListAsync(cancellationToken);
        return events
            .Select(e =>
            {
                var isGuest = e.StreamId.StartsWith("guest-", StringComparison.Ordinal);
                var entityId = e.StreamId[(e.StreamId.IndexOf('-', StringComparison.Ordinal) + 1)..];
                return new GuestActivity(e.EventType, isGuest ? "Guest" : "Booking", entityId, e.OccurredAt, ActorRole(e.Metadata));
            })
            .ToList();
    }

    /// <summary>The role from the event metadata, never the user id (staff identities are third-party data).</summary>
    internal static string ActorRole(string metadata)
    {
        try
        {
            using var document = JsonDocument.Parse(metadata);
            return document.RootElement.TryGetProperty("role", out var role)
                && role.ValueKind == JsonValueKind.String
                && role.GetString() is { } name
                && KnownRoles.Contains(name)
                ? name
                : SystemActor;
        }
        catch (JsonException)
        {
            return SystemActor;
        }
    }
}
