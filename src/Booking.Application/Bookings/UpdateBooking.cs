using Booking.Application.Abstractions;
using Booking.Application.Pricing;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using FluentValidation;

namespace Booking.Application.Bookings;

/// <summary>
/// F-14: replace the room and/or dates of a booking (R-08). Availability is re-checked excluding the booking
/// itself (the exclusion constraint compares other rows only) and the total is recalculated. F-72: the booking stays in
/// its hotel (a room of another hotel is "not found"), and "today" is that hotel's.
/// </summary>
public sealed record UpdateBooking(Guid BookingId, int RoomId, DateOnly CheckIn, DateOnly CheckOut) : IStayDates;

internal sealed class UpdateBookingValidator : AbstractValidator<UpdateBooking>
{
    public UpdateBookingValidator(IHotelClock clock)
    {
        RuleFor(c => c.RoomId).GreaterThan(0).WithErrorCode("invalid_value").WithMessage("Choose a room.");
        Include(new StayDatesValidator<UpdateBooking>(clock));
    }
}

internal sealed class UpdateBookingHandler(
    ICurrentUser currentUser,
    IBookingRepository bookings,
    IReferenceData referenceData,
    IPricingProvider pricing,
    IUnitOfWork unitOfWork,
    IHotelClock clock) : ICommandHandler<UpdateBooking, BookingDto>
{
    public async Task<Result<BookingDto>> HandleAsync(UpdateBooking command, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindAsync(command.BookingId, cancellationToken);
        if (booking is null)
        {
            return Result.Failure<BookingDto>(BookingErrors.BookingNotFound);
        }

        if (!GuestAccess.CanAccessBooking(currentUser, booking.GuestId, booking.HotelId))
        {
            return Result.Failure<BookingDto>(BookingErrors.NotYourBooking);
        }

        // Checked before the room so that a cancelled or started booking answers the same whatever the body says.
        var today = await clock.TodayForAsync(booking.HotelId, cancellationToken);
        if (!booking.IsModifiable(today))
        {
            return Result.Failure<BookingDto>(BookingDomainErrors.NotModifiable);
        }

        var room = await referenceData.FindRoomAsync(command.RoomId, cancellationToken);
        if (room is null || room.HotelId != booking.HotelId)
        {
            return Result.Failure<BookingDto>(BookingErrors.RoomNotFound);
        }

        if (!room.IsBookable)
        {
            return Result.Failure<BookingDto>(BookingErrors.RoomNotBookable);
        }

        var stay = StayPeriod.Create(command.CheckIn, command.CheckOut);
        if (stay.IsFailure)
        {
            return Result.Failure<BookingDto>(ValidationError.For("checkOut", stay.Error));
        }

        // The validator checked the default hotel's today; a hotel in another zone may be a day apart.
        if (command.CheckIn < today)
        {
            return Result.Failure<BookingDto>(new ValidationError(
                [new FieldError("checkIn", StayDateCodes.CheckInInPast, "Choose a check-in date from today onwards (hotel time).")]));
        }

        if (command.CheckIn > today.AddMonths(StayDatesValidator<UpdateBooking>.MaxMonthsAhead))
        {
            return Result.Failure<BookingDto>(new ValidationError(
                [new FieldError("checkIn", StayDateCodes.CheckInTooFar, $"Bookings open {StayDatesValidator<UpdateBooking>.MaxMonthsAhead} months ahead.")]));
        }

        var quote = await pricing.QuoteAsync(room.HotelId, room.RoomType, stay.Value, booking.GuestId, cancellationToken);
        var changed = booking.Change(room.Id, stay.Value, quote.Total, quote.Source, today, clock.UtcNow.ToUniversalTime(), room.HotelId);
        if (changed.IsFailure)
        {
            return Result.Failure<BookingDto>(changed.Error);
        }

        // Overlap with another booking -> 409 room_unavailable (exclusion constraint); a concurrent change of
        // this booking -> 409 concurrency_conflict (xmin token). Both are translated in the API (F-17).
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(BookingDto.From(booking, room, quote.Currency));
    }
}
