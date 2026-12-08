using Booking.Application.Bookings;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.ReadModels;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Bookings;

/// <summary>
/// <see cref="IGuestBookingsQuery"/> over the F-55 read model <c>read.GuestBookingHistory</c> (ADR 0007: queries read
/// denormalised rows; ADR 0018: simple reads stay in EF Core). Served by the <c>(GuestId, CheckIn DESC, BookingId DESC)</c>
/// index; the id breaks ties so pages never overlap or skip rows.
/// </summary>
public sealed class GuestBookingsQuery(BookingDbContext db) : IGuestBookingsQuery
{
    public async Task<(IReadOnlyList<BookingDto> Items, int TotalCount)> FindAsync(
        Guid guestId, BookingStatus? status, IReadOnlyCollection<int>? hotelIds, int skip, int take, CancellationToken cancellationToken)
    {
        var rows = db.Set<GuestBookingHistory>().AsNoTracking().Where(h => h.GuestId == guestId);
        if (status is { } wanted)
        {
            rows = rows.Where(h => h.Status == wanted);
        }

        if (hotelIds is not null)
        {
            // F-72: a residual filter on the guest's few rows; the (GuestId, CheckIn, BookingId) index still leads.
            rows = rows.Where(h => hotelIds.Contains(h.HotelId));
        }

        var total = await rows.CountAsync(cancellationToken);
        if (total == 0 || skip >= total)
        {
            return ([], total);
        }

        var page = await rows
            .OrderByDescending(h => h.CheckIn)
            .ThenByDescending(h => h.BookingId)
            .Skip(skip)
            .Take(take)
            .Select(h => new BookingDto(
                h.BookingId, h.GuestId, h.RoomId, h.RoomNumber, h.RoomType, h.CheckIn, h.CheckOut, h.Nights, h.Status,
                h.TotalAmount, BookingDto.DefaultCurrency, h.CreatedAt, h.UpdatedAt, h.HotelId))
            .ToListAsync(cancellationToken);
        return (page, total);
    }
}
