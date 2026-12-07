using Booking.Domain.Common;

namespace Booking.Domain.Bookings;

/// <summary>
/// The nights of a stay, <c>[CheckIn, CheckOut)</c> in the hotel's calendar (D-09): the checkout
/// day is free for the next guest (A-04). Mirrors the database rule <c>CHECK ("CheckOut" &gt; "CheckIn")</c>.
/// </summary>
public sealed record StayPeriod
{
    public static readonly DomainError InvalidDates =
        new("stay.invalid_dates", "Check-out must be at least one day after check-in.");

    private StayPeriod(DateOnly checkIn, DateOnly checkOut)
    {
        CheckIn = checkIn;
        CheckOut = checkOut;
    }

    public DateOnly CheckIn { get; }

    public DateOnly CheckOut { get; }

    public int Nights => CheckOut.DayNumber - CheckIn.DayNumber;

    public static Result<StayPeriod> Create(DateOnly checkIn, DateOnly checkOut) =>
        checkOut > checkIn
            ? Result.Success(new StayPeriod(checkIn, checkOut))
            : Result.Failure<StayPeriod>(InvalidDates);

    /// <summary>Half-open overlap, the same rule as the exclusion constraint (<c>daterange '[)' &amp;&amp;</c>).</summary>
    public bool Overlaps(StayPeriod other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return CheckIn < other.CheckOut && other.CheckIn < CheckOut;
    }
}
