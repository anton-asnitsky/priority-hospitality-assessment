using Booking.Application.Abstractions;
using Booking.Application.Pricing;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using FluentValidation;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Application.Bookings;

/// <summary>
/// F-13: book a room for a stay. <see cref="GuestId"/> is for Staff/Admin acting for a guest (F-45);
/// a Guest books for the guest id in their token.
/// </summary>
public sealed record CreateBooking(int RoomId, DateOnly CheckIn, DateOnly CheckOut, Guid? GuestId = null) : IStayDates;

internal sealed class CreateBookingValidator : AbstractValidator<CreateBooking>
{
    public CreateBookingValidator(IHotelClock clock)
    {
        RuleFor(c => c.RoomId).GreaterThan(0).WithErrorCode("invalid_value").WithMessage("Choose a room.");
        Include(new StayDatesValidator<CreateBooking>(clock));
    }
}

internal sealed class CreateBookingHandler(
    ICurrentUser currentUser,
    IReferenceData referenceData,
    IPricingProvider pricing,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IHotelClock clock) : ICommandHandler<CreateBooking, BookingDto>
{
    public async Task<Result<BookingDto>> HandleAsync(CreateBooking command, CancellationToken cancellationToken)
    {
        var guest = await ResolveGuestAsync(command, cancellationToken);
        if (guest.IsFailure)
        {
            return Result.Failure<BookingDto>(guest.Error);
        }

        var room = await referenceData.FindRoomAsync(command.RoomId, cancellationToken);
        if (room is null)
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

        var quote = await pricing.QuoteAsync(room.RoomType, stay.Value, cancellationToken);
        var booking = BookingEntity.Create(guest.Value, room.Id, stay.Value, quote.Total, clock.UtcNow.ToUniversalTime(), room.HotelId);
        bookings.Add(booking);

        // An overlapping booking committed meanwhile fails here on the exclusion constraint (ADR 0005)
        // and becomes 409 room_unavailable in the API's exception handler.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(BookingDto.From(booking, room, quote.Currency));
    }

    private async Task<Result<Guid>> ResolveGuestAsync(CreateBooking command, CancellationToken cancellationToken)
    {
        if (currentUser.Role == UserRole.Guest)
        {
            // A guest books for themself; naming another guest is an IDOR attempt (ADR 0014).
            if (currentUser.GuestId is not { } own || (command.GuestId is { } other && other != own))
            {
                return Result.Failure<Guid>(BookingErrors.NotYourGuestId);
            }

            return Result.Success(own);
        }

        if (currentUser.Role is UserRole.Staff or UserRole.Admin)
        {
            if (command.GuestId is not { } guestId)
            {
                return Result.Failure<Guid>(new ValidationError([new FieldError("guestId", "required", "Choose the guest to book for.")]));
            }

            return await referenceData.GuestExistsAsync(guestId, cancellationToken)
                ? Result.Success(guestId)
                : Result.Failure<Guid>(BookingErrors.GuestNotFound);
        }

        return Result.Failure<Guid>(BookingErrors.NotYourGuestId);
    }
}
