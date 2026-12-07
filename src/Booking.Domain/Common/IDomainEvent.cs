namespace Booking.Domain.Common;

/// <summary>Something that happened to an aggregate (ADR 0003, ADR 0007). Ids only, never personal data (ADR 0015).</summary>
public interface IDomainEvent
{
    /// <summary>UTC instant (D-09).</summary>
    DateTimeOffset OccurredAt { get; }
}

/// <summary>An aggregate that records domain events until the unit of work turns them into audit rows (F-18).</summary>
public interface IHasDomainEvents
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}
