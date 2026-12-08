using Booking.Application.Abstractions;
using Booking.Application.Hotels;
using Booking.Application.Security;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using FluentValidation;

namespace Booking.Application.Bookings;

/// <summary>
/// F-16: a guest's bookings, newest check-in first, optionally one status only (R-10). F-72: optionally one hotel only;
/// without <see cref="HotelId"/> the history spans every hotel, as a guest's history is theirs, not a hotel's.
/// </summary>
public sealed record GetGuestBookings(
    Guid GuestId, BookingStatus? Status = null, int Page = 1, int PageSize = GetGuestBookings.DefaultPageSize, int? HotelId = null)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Keeps the row offset small (at most 1,000,000 rows) and far from overflow.</summary>
    public const int MaxPage = 10_000;
}

/// <summary>OpenAPI <c>BookingPage</c>.</summary>
public sealed record BookingPage(IReadOnlyList<BookingDto> Items, int Page, int PageSize, int TotalCount);

/// <summary>
/// Read port for booking lists (ADR 0003: queries bypass the repository). F-55: served by the denormalised guest
/// history read model, so the answer is already in the shape of the contract.
/// </summary>
public interface IGuestBookingsQuery
{
    /// <returns>
    /// One page ordered by check-in descending, then id descending (stable paging), and the total count. F-72:
    /// <c>hotelIds</c> keeps only bookings in those hotels; null keeps every hotel.
    /// </returns>
    Task<(IReadOnlyList<BookingDto> Items, int TotalCount)> FindAsync(
        Guid guestId, BookingStatus? status, IReadOnlyCollection<int>? hotelIds, int skip, int take, CancellationToken cancellationToken);
}

internal sealed class GetGuestBookingsValidator : AbstractValidator<GetGuestBookings>
{
    public GetGuestBookingsValidator(IHotelDirectory hotels)
    {
        When(q => q.HotelId is not null, () => RuleFor(q => q.HotelId!.Value)
            .MustAsync(hotels.ExistsAsync).OverridePropertyName("hotelId")
            .WithErrorCode(HotelCodes.UnknownHotel).WithMessage(HotelCodes.UnknownHotelMessage));
        RuleFor(q => q.Page).InclusiveBetween(1, GetGuestBookings.MaxPage).WithErrorCode("invalid_value")
            .WithMessage($"Page must be between 1 and {GetGuestBookings.MaxPage}.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, GetGuestBookings.MaxPageSize).WithErrorCode("invalid_value")
            .WithMessage($"Page size must be between 1 and {GetGuestBookings.MaxPageSize}.");
        RuleFor(q => q.Status).IsInEnum().WithErrorCode("invalid_value").WithMessage("Unknown booking status.");
    }
}

internal sealed class GetGuestBookingsHandler(ICurrentUser currentUser, IReferenceData referenceData, IGuestBookingsQuery bookings)
    : IQueryHandler<GetGuestBookings, BookingPage>
{
    public async Task<Result<BookingPage>> HandleAsync(GetGuestBookings query, CancellationToken cancellationToken)
    {
        // Ownership first: a guest asking for another id gets 403 without a lookup, so the answer never tells a
        // guest whether that id exists (as in F-13). Staff and Admin may learn it (404).
        if (!GuestAccess.CanAccess(currentUser, query.GuestId))
        {
            return Result.Failure<BookingPage>(BookingErrors.NotYourBooking);
        }

        if (!await referenceData.GuestExistsAsync(query.GuestId, cancellationToken))
        {
            return Result.Failure<BookingPage>(BookingErrors.GuestNotFound);
        }

        // F-72: Staff list only their hotels' bookings; a hotel filter narrows that further, never widens it.
        IReadOnlyCollection<int>? hotels = GuestAccess.HotelScope(currentUser) is { } scope
            ? (query.HotelId is { } wanted ? [.. scope.Where(h => h == wanted)] : scope)
            : query.HotelId is { } hotelId ? [hotelId] : null;
        var (items, total) = await bookings.FindAsync(
            query.GuestId, query.Status, hotels, (query.Page - 1) * query.PageSize, query.PageSize, cancellationToken);
        return Result.Success(new BookingPage(items, query.Page, query.PageSize, total));
    }
}
