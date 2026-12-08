using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Domain.Common;

namespace Booking.Application.Bookings;

/// <summary>F-14: one booking, for its guest, Staff of its hotel (F-72) or an Admin (R-07).</summary>
public sealed record GetBooking(Guid BookingId);

internal sealed class GetBookingHandler(ICurrentUser currentUser, IBookingRepository bookings, IReferenceData referenceData)
    : IQueryHandler<GetBooking, BookingDto>
{
    public async Task<Result<BookingDto>> HandleAsync(GetBooking query, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindAsync(query.BookingId, cancellationToken);
        if (booking is null)
        {
            return Result.Failure<BookingDto>(BookingErrors.BookingNotFound);
        }

        if (!GuestAccess.CanAccessBooking(currentUser, booking.GuestId, booking.HotelId))
        {
            return Result.Failure<BookingDto>(BookingErrors.NotYourBooking);
        }

        // RoomId is a foreign key, so the room exists.
        var room = await referenceData.FindRoomAsync(booking.RoomId, cancellationToken)
            ?? throw new InvalidOperationException($"Room {booking.RoomId} of booking {booking.Id} is missing.");
        return Result.Success(BookingDto.From(booking, room));
    }
}
