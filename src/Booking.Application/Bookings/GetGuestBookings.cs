using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using FluentValidation;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Application.Bookings;

/// <summary>F-16: a guest's bookings, newest check-in first, optionally one status only (R-10).</summary>
public sealed record GetGuestBookings(Guid GuestId, BookingStatus? Status = null, int Page = 1, int PageSize = GetGuestBookings.DefaultPageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Keeps the row offset small (at most 1,000,000 rows) and far from overflow.</summary>
    public const int MaxPage = 10_000;
}

/// <summary>OpenAPI <c>BookingPage</c>.</summary>
public sealed record BookingPage(IReadOnlyList<BookingDto> Items, int Page, int PageSize, int TotalCount);

/// <summary>Read port for booking lists (ADR 0003: queries bypass the repository).</summary>
public interface IGuestBookingsQuery
{
    /// <returns>One page ordered by check-in descending, then id descending (stable paging), and the total count.</returns>
    Task<(IReadOnlyList<(BookingEntity Booking, Room Room)> Items, int TotalCount)> FindAsync(
        Guid guestId, BookingStatus? status, int skip, int take, CancellationToken cancellationToken);
}

internal sealed class GetGuestBookingsValidator : AbstractValidator<GetGuestBookings>
{
    public GetGuestBookingsValidator()
    {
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

        var (items, total) = await bookings.FindAsync(
            query.GuestId, query.Status, (query.Page - 1) * query.PageSize, query.PageSize, cancellationToken);
        return Result.Success(new BookingPage(
            [.. items.Select(item => BookingDto.From(item.Booking, item.Room))], query.Page, query.PageSize, total));
    }
}
