using Booking.Domain.Rooms;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Application.Abstractions;

/// <summary>Write-side port for the booking aggregate (ADR 0003: repositories only for aggregates).</summary>
public interface IBookingRepository
{
    void Add(BookingEntity booking);

    /// <summary>The booking, tracked for changes; null when the id is unknown.</summary>
    Task<BookingEntity?> FindAsync(Guid bookingId, CancellationToken cancellationToken);
}

/// <summary>Reference data the booking use cases need: rooms and the existence of guests.</summary>
public interface IReferenceData
{
    Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken);

    Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken);
}

/// <summary>Commits the use case's changes in one transaction; database outcomes surface as exceptions (ADR 0005).</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
