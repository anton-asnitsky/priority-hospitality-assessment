namespace Booking.Domain.Common;

/// <summary>Outcome of an operation that can fail with a <see cref="DomainError"/> (ADR 0003: errors are values).</summary>
public class Result
{
    protected Result(bool isSuccess, DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (isSuccess == (error != DomainError.None))
        {
            throw new ArgumentException("A success has no error and a failure needs one.", nameof(error));
        }

        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public DomainError Error { get; }

    public static Result Success() => new(true, DomainError.None);

    public static Result Failure(DomainError error) => new(false, error);

    public static Result<TValue> Success<TValue>(TValue value) => new(value, true, DomainError.None);

    public static Result<TValue> Failure<TValue>(DomainError error) => new(default, false, error);
}

/// <summary>Outcome of an operation that returns a <typeparamref name="TValue"/> or fails with a <see cref="DomainError"/>.</summary>
public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    internal Result(TValue? value, bool isSuccess, DomainError error)
        : base(isSuccess, error) => _value = value;

    /// <summary>The value of a successful result.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public TValue Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"A failed result has no value (error '{Error.Code}').");
}
