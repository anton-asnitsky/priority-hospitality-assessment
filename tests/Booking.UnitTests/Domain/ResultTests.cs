using Booking.Domain.Common;

namespace Booking.UnitTests.Domain;

public class ResultTests
{
    private static readonly DomainError SampleError = new("booking.not_found", "Booking was not found.");

    [Fact]
    public void Success_has_no_error()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Error.ShouldBe(DomainError.None);
    }

    [Fact]
    public void Failure_carries_its_error()
    {
        var result = Result.Failure(SampleError);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(SampleError);
    }

    [Fact]
    public void Failure_without_an_error_is_rejected()
    {
        Should.Throw<ArgumentException>(() => Result.Failure(DomainError.None));
    }

    [Fact]
    public void Success_with_value_exposes_the_value()
    {
        var result = Result.Success(42);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
    }

    [Fact]
    public void Failed_value_result_has_no_value()
    {
        var result = Result.Failure<int>(SampleError);

        result.IsFailure.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => result.Value)
            .Message.ShouldContain(SampleError.Code);
    }
}
