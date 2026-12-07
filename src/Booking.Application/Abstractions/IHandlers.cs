using Booking.Domain.Common;

namespace Booking.Application.Abstractions;

/// <summary>Handles a state-changing use case (ADR 0003: handlers, no mediator library - D-02).</summary>
public interface ICommandHandler<in TCommand, TResult>
    where TCommand : notnull
{
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}

/// <summary>Handles a read-only use case (ADR 0003).</summary>
public interface IQueryHandler<in TQuery, TResult>
    where TQuery : notnull
{
    Task<Result<TResult>> HandleAsync(TQuery query, CancellationToken cancellationToken);
}
