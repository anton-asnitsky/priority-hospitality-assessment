using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Domain.Common;

namespace Booking.Application.Bookings;

/// <summary>F-15: cancel a booking (R-09, soft delete). Idempotent: an already cancelled booking succeeds unchanged.</summary>
public sealed record CancelBooking(Guid BookingId);

internal sealed class CancelBookingHandler(
    ICurrentUser currentUser,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IHotelClock clock) : ICommandHandler<CancelBooking, bool>
{
    /// <returns>True when cancelled now, false when it was already cancelled.</returns>
    public async Task<Result<bool>> HandleAsync(CancelBooking command, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindAsync(command.BookingId, cancellationToken);
        if (booking is null)
        {
            return Result.Failure<bool>(BookingErrors.BookingNotFound);
        }

        if (!GuestAccess.CanAccessBooking(currentUser, booking.GuestId, booking.HotelId))
        {
            return Result.Failure<bool>(BookingErrors.NotYourBooking);
        }

        // F-72: the last day to cancel is the day before check-in in the booking's hotel.
        var today = await clock.TodayForAsync(booking.HotelId, cancellationToken);
        var cancelled = booking.Cancel(today, clock.UtcNow.ToUniversalTime());
        if (cancelled.IsFailure || !cancelled.Value)
        {
            return cancelled;
        }

        // A concurrent change of this booking -> 409 concurrency_conflict (xmin), translated in the API (F-17).
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return cancelled;
    }
}
