using Booking.Application.Abstractions;
using Booking.Application.Validation;
using FluentValidation;

namespace Booking.UnitTests.Application;

public class StayDatesValidatorTests
{
    private static readonly DateOnly Today = new(2027, 1, 10);
    private readonly StayDatesValidator<Stay> _validator = new(new FixedHotelClock(Today));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 3)]
    [InlineData(0, StayDatesValidator<Stay>.MaxNights)]
    public void Valid_stays_pass(int daysFromToday, int nights)
    {
        var checkIn = Today.AddDays(daysFromToday);

        _validator.Validate(new Stay(checkIn, checkIn.AddDays(nights))).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Checkin_before_the_hotels_today_is_rejected()
    {
        var result = _validator.Validate(new Stay(Today.AddDays(-1), Today.AddDays(2)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckIn)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckInInPast));
    }

    [Fact]
    public void Checkin_up_to_18_months_ahead_is_allowed_and_later_is_rejected()
    {
        var limit = Today.AddMonths(StayDatesValidator<Stay>.MaxMonthsAhead);

        _validator.Validate(new Stay(limit, limit.AddDays(1))).IsValid.ShouldBeTrue();
        _validator.Validate(new Stay(limit.AddDays(1), limit.AddDays(2))).Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckIn)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckInTooFar));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Checkout_must_be_after_checkin(int nights)
    {
        var result = _validator.Validate(new Stay(Today, Today.AddDays(nights)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckOut)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckOutAfterCheckIn),
            e => e.ErrorMessage.ShouldBe("Check-out must be after check-in."));
    }

    [Fact]
    public void Stays_longer_than_30_nights_are_rejected()
    {
        var result = _validator.Validate(new Stay(Today, Today.AddDays(StayDatesValidator<Stay>.MaxNights + 1)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.ErrorCode.ShouldBe(StayDateCodes.MaxStayExceeded),
            e => e.ErrorMessage.ShouldBe("Stays are limited to 30 nights."));
    }

    [Fact]
    public void A_request_validator_includes_the_stay_rules()
    {
        var validator = new SearchValidator(new FixedHotelClock(Today));

        var result = validator.Validate(new Stay(Today.AddDays(-1), Today.AddDays(-1)));

        result.Errors.Select(e => e.ErrorCode).ShouldBe([StayDateCodes.CheckInInPast, StayDateCodes.CheckOutAfterCheckIn], ignoreOrder: true);
    }

    public sealed record Stay(DateOnly CheckIn, DateOnly CheckOut) : IStayDates;

    private sealed class SearchValidator : AbstractValidator<Stay>
    {
        public SearchValidator(IHotelClock clock) => Include(new StayDatesValidator<Stay>(clock));
    }
}

/// <summary>A clock frozen on one hotel date.</summary>
public sealed class FixedHotelClock(DateOnly today) : IHotelClock
{
    public DateTimeOffset UtcNow => new(today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    public DateOnly Today => today;
}
