using Booking.Application.Abstractions;
using FluentValidation;

namespace Booking.Application.Validation;

/// <summary>A request that carries stay dates (availability search, create and change booking).</summary>
public interface IStayDates
{
    DateOnly CheckIn { get; }

    DateOnly CheckOut { get; }

    /// <summary>
    /// F-72: the hotel whose "today" the check-in is checked against, or null when the request does not name one
    /// (a change of a booking: the handler re-checks against the booking's hotel).
    /// </summary>
    int? StayHotelId => null;
}

/// <summary>
/// The stay-date rules of the contract (OpenAPI <c>ValidationError</c> examples, features plan F-12/F-13):
/// check-in not before the hotel's today (D-09) and at most 18 months ahead, check-out after check-in,
/// at most 30 nights.
/// Include it from a request's validator: <c>Include(new StayDatesValidator&lt;T&gt;(clock))</c>.
/// </summary>
public sealed class StayDatesValidator<TRequest> : AbstractValidator<TRequest>
    where TRequest : IStayDates
{
    public const int MaxNights = 30;

    /// <summary>Booking horizon: check-in at most this many months after the hotel's today (decided 2026-12-07, same as the SPA).</summary>
    public const int MaxMonthsAhead = 18;

    public StayDatesValidator(IHotelClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);

        RuleFor(r => r.CheckIn)
            .MustAsync(async (request, checkIn, cancellationToken) => checkIn >= await TodayAsync(clock, request, cancellationToken))
            .WithErrorCode(StayDateCodes.CheckInInPast)
            .WithMessage("Choose a check-in date from today onwards (hotel time).")
            .MustAsync(async (request, checkIn, cancellationToken) =>
                checkIn <= (await TodayAsync(clock, request, cancellationToken)).AddMonths(MaxMonthsAhead))
            .WithErrorCode(StayDateCodes.CheckInTooFar)
            .WithMessage($"Bookings open {MaxMonthsAhead} months ahead.");

        RuleFor(r => r.CheckOut)
            .Must((request, checkOut) => checkOut > request.CheckIn)
            .WithErrorCode(StayDateCodes.CheckOutAfterCheckIn)
            .WithMessage("Check-out must be after check-in.")
            .DependentRules(() => RuleFor(r => r.CheckOut)
                .Must((request, checkOut) => checkOut.DayNumber - request.CheckIn.DayNumber <= MaxNights)
                .WithErrorCode(StayDateCodes.MaxStayExceeded)
                .WithMessage($"Stays are limited to {MaxNights} nights."));
    }

    private static ValueTask<DateOnly> TodayAsync(IHotelClock clock, TRequest request, CancellationToken cancellationToken) =>
        request.StayHotelId is { } hotelId ? clock.TodayForAsync(hotelId, cancellationToken) : ValueTask.FromResult(clock.Today);
}

/// <summary>Stable error codes of the stay-date rules (the SPA maps them to i18n keys).</summary>
public static class StayDateCodes
{
    public const string CheckInInPast = "checkin_in_past";
    public const string CheckInTooFar = "checkin_too_far";
    public const string CheckOutAfterCheckIn = "checkout_after_checkin";
    public const string MaxStayExceeded = "max_stay_exceeded";
}
