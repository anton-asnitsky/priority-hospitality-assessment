using System.Text.Json;
using Booking.Contracts;

namespace Pricing.Api.Application;

/// <summary>An event about a loyalty member: a tier change or the guest's erasure.</summary>
public abstract record MemberEvent(Guid GuestId);

public sealed record MemberTierChanged(TierChange Change) : MemberEvent(Change.GuestId);

public sealed record MemberErased(Guid GuestId) : MemberEvent(GuestId);

/// <summary>
/// Reads <c>LoyaltyTierChanged</c> (producer <c>loyalty</c>, stream <c>member-{guestId}</c>) and <c>GuestErased</c>
/// (producer <c>booking</c>, stream <c>guest-{guestId}</c>) for the <c>MemberTiers</c> projection (F-71). Each queue
/// accepts only its own event type (<c>expectedType</c> of <see cref="Read"/>), so a publisher on one exchange cannot forge the
/// other's events, and the stream must belong to the guest in the data. Anything malformed is permanent
/// (<c>schema_invalid</c>, <c>unknown_event_type</c>) and goes to the dead-letter queue without retries.
/// </summary>
public static class MemberEventReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    /// <param name="body">The delivery body.</param>
    /// <param name="expectedType"><c>LoyaltyTierChanged</c> or <c>GuestErased</c>: the one type the delivering queue is bound to.</param>
    public static MemberEvent Read(ReadOnlyMemory<byte> body, string expectedType)
    {
        EventEnvelope envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EventEnvelope>(body.Span, Json) ?? throw new JsonException("Empty envelope.");
        }
        catch (JsonException ex)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not valid JSON of envelope v1.", ex);
        }

        if (envelope.EventId == Guid.Empty || envelope.Version != 1 || envelope.StreamVersion < 1)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not an event of version 1.");
        }

        if (envelope.EventType != expectedType)
        {
            throw new UnprocessableEventException("unknown_event_type", "This queue does not take the event type.");
        }

        try
        {
            return (envelope.Producer, envelope.EventType) switch
            {
                (LoyaltyEvents.Producer, LoyaltyEvents.TierChanged) => TierChanged(envelope, Data<LoyaltyTierChangedV1>(envelope)),
                (BookingEvents.Producer, BookingEvents.GuestErased) => Erased(envelope, Data<GuestErasedV1>(envelope)),
                _ => throw new UnprocessableEventException("unknown_event_type", "This consumer does not handle the event type."),
            };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new UnprocessableEventException("schema_invalid", "The event data does not match its schema.", ex);
        }
    }

    private static T Data<T>(EventEnvelope envelope) =>
        envelope.Data.ValueKind == JsonValueKind.Object
            ? envelope.Data.Deserialize<T>(Json) ?? throw new JsonException("Empty event data.")
            : throw new JsonException("Event data is not an object.");

    private static MemberTierChanged TierChanged(EventEnvelope envelope, LoyaltyTierChangedV1 data)
    {
        if (data.GuestId == Guid.Empty || envelope.StreamId != LoyaltyEvents.StreamId(data.GuestId))
        {
            throw new ArgumentException("The guest id is missing or the stream is not the member's.", nameof(envelope));
        }

        // An unknown tier is kept as no tier by the projection (the schema allows new tiers: no benefit).
        return new MemberTierChanged(new TierChange(data.GuestId, data.Tier, envelope.StreamVersion));
    }

    private static MemberErased Erased(EventEnvelope envelope, GuestErasedV1 data)
    {
        if (data.GuestId == Guid.Empty || envelope.StreamId != $"guest-{data.GuestId}")
        {
            throw new ArgumentException("The guest id is missing or the stream is not the erased guest's.", nameof(envelope));
        }

        return new MemberErased(data.GuestId);
    }
}
