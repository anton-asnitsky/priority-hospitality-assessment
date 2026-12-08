using Booking.Application.Abstractions;
using Booking.Application.Validation;
using FluentValidation;

namespace Booking.UnitTests.Application;

public class StayDatesValidatorTests
{
    private static readonly DateOnly Today = new(2027, 1, 10);
    private readonly StayDatesValidator<Stay> _validator = new(new FixedHotelClock(Today, new Dictionary<int, DateOnly> { [2] = Today.AddDays(1) }));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 3)]
    [InlineData(0, StayDatesValidator<Stay>.MaxNights)]
    public async Task Valid_stays_pass(int daysFromToday, int nights)
    {
        var checkIn = Today.AddDays(daysFromToday);

        (await ValidateAsync(new Stay(checkIn, checkIn.AddDays(nights)))).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task Checkin_before_the_hotels_today_is_rejected()
    {
        var result = await ValidateAsync(new Stay(Today.AddDays(-1), Today.AddDays(2)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckIn)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckInInPast));
    }

    [Fact]
    public async Task Checkin_up_to_18_months_ahead_is_allowed_and_later_is_rejected()
    {
        var limit = Today.AddMonths(StayDatesValidator<Stay>.MaxMonthsAhead);

        (await ValidateAsync(new Stay(limit, limit.AddDays(1)))).IsValid.ShouldBeTrue();
        (await ValidateAsync(new Stay(limit.AddDays(1), limit.AddDays(2)))).Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckIn)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckInTooFar));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task Checkout_must_be_after_checkin(int nights)
    {
        var result = await ValidateAsync(new Stay(Today, Today.AddDays(nights)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.PropertyName.ShouldBe(nameof(Stay.CheckOut)),
            e => e.ErrorCode.ShouldBe(StayDateCodes.CheckOutAfterCheckIn),
            e => e.ErrorMessage.ShouldBe("Check-out must be after check-in."));
    }

    [Fact]
    public async Task Stays_longer_than_30_nights_are_rejected()
    {
        var result = await ValidateAsync(new Stay(Today, Today.AddDays(StayDatesValidator<Stay>.MaxNights + 1)));

        result.Errors.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.ErrorCode.ShouldBe(StayDateCodes.MaxStayExceeded),
            e => e.ErrorMessage.ShouldBe("Stays are limited to 30 nights."));
    }

    [Fact]
    public async Task A_request_validator_includes_the_stay_rules()
    {
        var validator = new SearchValidator(new FixedHotelClock(Today));

        var result = await validator.ValidateAsync(new Stay(Today.AddDays(-1), Today.AddDays(-1)), TestContext.Current.CancellationToken);

        result.Errors.Select(e => e.ErrorCode).ShouldBe([StayDateCodes.CheckInInPast, StayDateCodes.CheckOutAfterCheckIn], ignoreOrder: true);
    }

    [Fact]
    public async Task F72_checkin_is_checked_against_the_named_hotels_today()
    {
        // Hotel 2 is already a day further (another zone): today in hotel 1 is in the past there.
        (await ValidateAsync(new Stay(Today, Today.AddDays(1), HotelId: 1))).IsValid.ShouldBeTrue();
        (await ValidateAsync(new Stay(Today, Today.AddDays(1), HotelId: 2))).Errors.ShouldHaveSingleItem()
            .ErrorCode.ShouldBe(StayDateCodes.CheckInInPast);
        (await ValidateAsync(new Stay(Today.AddDays(1), Today.AddDays(2), HotelId: 2))).IsValid.ShouldBeTrue();
    }

    private Task<FluentValidation.Results.ValidationResult> ValidateAsync(Stay stay) =>
        _validator.ValidateAsync(stay, TestContext.Current.CancellationToken);

    public sealed record Stay(DateOnly CheckIn, DateOnly CheckOut, int? HotelId = null) : IStayDates
    {
        int? IStayDates.StayHotelId => HotelId;
    }

    private sealed class SearchValidator : AbstractValidator<Stay>
    {
        public SearchValidator(IHotelClock clock) => Include(new StayDatesValidator<Stay>(clock));
    }
}

/// <summary>A clock frozen on one hotel date; F-72: optionally another date for some hotels (a hotel in another zone).</summary>
public sealed class FixedHotelClock(DateOnly today, IReadOnlyDictionary<int, DateOnly>? hotelToday = null) : IHotelClock
{
    public DateTimeOffset UtcNow => new(today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    public DateOnly Today => today;

    public ValueTask<DateOnly> TodayForAsync(int hotelId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(hotelToday?.GetValueOrDefault(hotelId, today) ?? today);
}

/// <summary>F-72: the two seeded hotels.</summary>
public sealed class FakeHotels : Booking.Application.Hotels.IHotelDirectory
{
    public static IReadOnlyList<Booking.Application.Hotels.HotelDto> All { get; } =
    [
        new(1, "Grand Hotel", "Tel Aviv", "Asia/Jerusalem"),
        new(2, "Red Sea Resort", "Eilat", "Asia/Jerusalem"),
    ];

    public Task<IReadOnlyList<Booking.Application.Hotels.HotelDto>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(All);
}
