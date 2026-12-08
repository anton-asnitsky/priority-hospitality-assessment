using Booking.Application.Abstractions;
using Booking.Application.Hotels;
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
/// a Guest books for the guest id in their token. <see cref="IdempotencyKey"/> (D-08, M5): a retry with the same key and
/// request returns the first booking instead of a second one (or a 409); another request under the key is a 422.
/// F-72: <see cref="HotelId"/> defaults to the Grand Hotel and the room must be one of the hotel's.
/// </summary>
public sealed record CreateBooking(
    int RoomId, DateOnly CheckIn, DateOnly CheckOut, Guid? GuestId = null, Guid? IdempotencyKey = null, int HotelId = Domain.Rooms.Room.DefaultHotelId)
    : IStayDates
{
    int? IStayDates.StayHotelId => HotelId;

    /// <summary>SHA-256 of the request fields, without the key: what "the same request" means for a replay.</summary>
    public string RequestHash()
    {
        var fields = new List<string>
        {
            RoomId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            CheckIn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            CheckOut.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            GuestId?.ToString() ?? string.Empty,
        };
        if (HotelId != Domain.Rooms.Room.DefaultHotelId)
        {
            // F-72: appended only for another hotel, so keys stored before hotels existed still replay.
            fields.Add(HotelId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var canonical = string.Join('|', fields);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
    }
}

internal sealed class CreateBookingValidator : AbstractValidator<CreateBooking>
{
    public CreateBookingValidator(IHotelClock clock, IHotelDirectory hotels)
    {
        RuleFor(c => c.RoomId).GreaterThan(0).WithErrorCode("invalid_value").WithMessage("Choose a room.");
        RuleFor(c => c.HotelId)
            .MustAsync(hotels.ExistsAsync).WithErrorCode(HotelCodes.UnknownHotel).WithMessage(HotelCodes.UnknownHotelMessage);
        Include(new StayDatesValidator<CreateBooking>(clock));
    }
}

internal sealed class CreateBookingHandler(
    ICurrentUser currentUser,
    IReferenceData referenceData,
    IPricingProvider pricing,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IHotelClock clock,
    IIdempotencyStore idempotency) : ICommandHandler<CreateBooking, BookingDto>
{
    public async Task<Result<BookingDto>> HandleAsync(CreateBooking command, CancellationToken cancellationToken)
    {
        // Keys are per user: another user's key, even the same value, is never replayed (D-08).
        var keyed = command.IdempotencyKey is { } key && currentUser.UserId is { } userId ? (UserId: userId, Key: key) : ((Guid UserId, Guid Key)?)null;
        var requestHash = command.RequestHash();

        // Authorisation first, also for a replay: a key never returns what the caller may not see now (ADR 0014).
        var guest = await ResolveGuestAsync(command, cancellationToken);
        if (guest.IsFailure)
        {
            return Result.Failure<BookingDto>(guest.Error);
        }

        if (keyed is { } k && await ReplayAsync(k.UserId, k.Key, requestHash, guest.Value, cancellationToken) is { } replay)
        {
            return replay;
        }

        var room = await referenceData.FindRoomAsync(command.RoomId, cancellationToken);
        if (room is null || room.HotelId != command.HotelId)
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

        var quote = await pricing.QuoteAsync(room.HotelId, room.RoomType, stay.Value, guest.Value, cancellationToken);
        var booking = BookingEntity.Create(guest.Value, room.Id, stay.Value, quote.Total, clock.UtcNow.ToUniversalTime(), room.HotelId, quote.Source);
        bookings.Add(booking);
        var created = BookingDto.From(booking, room, quote.Currency);
        if (keyed is { } entry)
        {
            idempotency.Remember(entry.UserId, entry.Key, requestHash, created);
        }

        // An overlapping booking committed meanwhile fails here on the exclusion constraint (ADR 0005)
        // and becomes 409 room_unavailable in the API's exception handler.
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (keyed is not null && exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // A concurrent retry with the same key committed first: our insert failed on its key (or its booking's
            // nights). Answer as that request did; anything else is a real error.
            if (await ReplayAsync(keyed.Value.UserId, keyed.Value.Key, requestHash, guest.Value, CancellationToken.None) is { } concurrent)
            {
                return concurrent;
            }

            throw;
        }

        return Result.Success(created);
    }

    /// <summary>
    /// The booking created under the key, as it is now (a booking cancelled since is returned as Cancelled), or null
    /// when the key is unused. Only for the guest the caller may book for now.
    /// </summary>
    private async Task<Result<BookingDto>?> ReplayAsync(Guid userId, Guid key, string requestHash, Guid guestId, CancellationToken cancellationToken)
    {
        var stored = await idempotency.FindAsync(userId, key, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        if (!string.Equals(stored.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return Result.Failure<BookingDto>(BookingErrors.IdempotencyKeyReused);
        }

        if (stored.Booking.GuestId != guestId)
        {
            return Result.Failure<BookingDto>(BookingErrors.NotYourGuestId);
        }

        var current = await bookings.FindAsync(stored.Booking.Id, cancellationToken);
        // F-72: a replay answers only a caller who may see the booking now (defence in depth: a booking keeps its hotel).
        if (current is not null && !GuestAccess.CanAccessBooking(currentUser, current.GuestId, current.HotelId))
        {
            return Result.Failure<BookingDto>(BookingErrors.NotYourHotel);
        }

        var room = current is null ? null : await referenceData.FindRoomAsync(current.RoomId, cancellationToken);
        return Result.Success(current is null || room is null ? stored.Booking : BookingDto.From(current, room, stored.Booking.Currency));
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
            // F-72: Staff book on a guest's behalf only at their own hotels (T-19).
            if (!GuestAccess.WorksAt(currentUser, command.HotelId))
            {
                return Result.Failure<Guid>(BookingErrors.NotYourHotel);
            }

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
