using Booking.Application.Abstractions;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Bookings;

/// <summary>EF Core adapters of the booking ports; one <see cref="BookingDbContext"/> per request is the unit of work.</summary>
public sealed class BookingStore(BookingDbContext db) : IBookingRepository, IReferenceData, IUnitOfWork
{
    public void Add(BookingEntity booking) => db.Bookings.Add(booking);

    public Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken) =>
        db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken);

    public Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.AnyAsync(g => g.Id == guestId, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
