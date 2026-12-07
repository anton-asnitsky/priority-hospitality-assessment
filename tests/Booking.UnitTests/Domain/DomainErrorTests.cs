using Booking.Domain.Bookings;
using Booking.Domain.Common;

namespace Booking.UnitTests.Domain;

public class DomainErrorTests
{
    [Fact]
    public void Factories_set_the_error_type()
    {
        DomainError.Validation("a", "A").Type.ShouldBe(ErrorType.Validation);
        DomainError.NotFound("b", "B").Type.ShouldBe(ErrorType.NotFound);
        DomainError.Conflict("c", "C").Type.ShouldBe(ErrorType.Conflict);
        DomainError.Forbidden("d", "D").Type.ShouldBe(ErrorType.Forbidden);
        DomainError.Unauthorized("f", "F").Type.ShouldBe(ErrorType.Unauthorized);
        new DomainError("e", "E").Type.ShouldBe(ErrorType.Failure);
    }

    [Fact]
    public void Stay_period_error_uses_the_contract_code()
    {
        StayPeriod.InvalidDates.Code.ShouldBe("checkout_after_checkin");
        StayPeriod.InvalidDates.Type.ShouldBe(ErrorType.Validation);
    }
}
