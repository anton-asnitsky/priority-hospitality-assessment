using Booking.Application.Abstractions;
using Booking.Domain.Common;
using FluentValidation;
using FluentValidation.Results;

namespace Booking.Application.Validation;

/// <summary>Runs every <see cref="IValidator{T}"/> of the request; the handler only sees valid input (ADR 0003 decorators).</summary>
internal sealed class ValidatingCommandHandler<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    IEnumerable<IValidator<TCommand>> validators) : ICommandHandler<TCommand, TResult>
    where TCommand : notnull
{
    public async Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        var error = await RequestValidation.ValidateAsync(command, validators, cancellationToken);
        return error is null
            ? await inner.HandleAsync(command, cancellationToken)
            : Result.Failure<TResult>(error);
    }
}

/// <inheritdoc cref="ValidatingCommandHandler{TCommand, TResult}"/>
internal sealed class ValidatingQueryHandler<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    IEnumerable<IValidator<TQuery>> validators) : IQueryHandler<TQuery, TResult>
    where TQuery : notnull
{
    public async Task<Result<TResult>> HandleAsync(TQuery query, CancellationToken cancellationToken)
    {
        var error = await RequestValidation.ValidateAsync(query, validators, cancellationToken);
        return error is null
            ? await inner.HandleAsync(query, cancellationToken)
            : Result.Failure<TResult>(error);
    }
}

/// <summary>Shared validation step of the decorators.</summary>
public static class RequestValidation
{
    /// <summary>Runs the validators and returns a <see cref="ValidationError"/>, or <see langword="null"/> when the request is valid.</summary>
    public static async Task<ValidationError?> ValidateAsync<TRequest>(
        TRequest request,
        IEnumerable<IValidator<TRequest>> validators,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(validators);
        var failures = new List<ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, cancellationToken);
            failures.AddRange(result.Errors);
        }

        return failures.Count == 0
            ? null
            : new ValidationError([.. failures.Select(f => new FieldError(ToCamelCase(f.PropertyName), ToErrorCode(f.ErrorCode), f.ErrorMessage))]);
    }

    /// <summary>
    /// A rule without <c>WithErrorCode</c> gets FluentValidation's default, a class name such as
    /// <c>NotEmptyValidator</c>; it becomes <c>not_empty</c> so no .NET type name reaches a client.
    /// </summary>
    public static string ToErrorCode(string errorCode)
    {
        ArgumentNullException.ThrowIfNull(errorCode);
        if (!errorCode.EndsWith("Validator", StringComparison.Ordinal))
        {
            return errorCode;
        }

        var name = errorCode[..^"Validator".Length];
        var builder = new System.Text.StringBuilder(name.Length + 4);
        foreach (var c in name)
        {
            if (char.IsUpper(c) && builder.Length > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.Length == 0 ? "invalid_value" : builder.ToString();
    }

    /// <summary><c>CheckIn</c> -> <c>checkIn</c>, <c>Guest.Email</c> -> <c>guest.email</c>: field names as on the wire.</summary>
    public static string ToCamelCase(string propertyPath)
    {
        ArgumentNullException.ThrowIfNull(propertyPath);
        return string.Join('.', propertyPath.Split('.').Select(part =>
            part.Length == 0 || char.IsLower(part[0]) ? part : char.ToLowerInvariant(part[0]) + part[1..]));
    }
}
