using Booking.Domain.Common;

namespace Booking.Domain.Guests;

/// <summary>A hotel guest (R-12). Names, e-mail and phone are personal data.</summary>
public sealed class Guest : IHasDomainEvents
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 32;

    /// <summary>ADR 0015 step 2: what an erased guest's name fields hold.</summary>
    public const string ErasedFirstName = "Erased";
    public const string ErasedLastName = "Guest";

    private readonly List<IDomainEvent> _domainEvents = [];

    private Guest()
    {
        FirstName = LastName = Email = Phone = string.Empty;
    }

    private Guest(Guid id, string firstName, string lastName, string email, string phone)
    {
        Id = id;
        FirstName = firstName;
        LastName = lastName;
        Email = email;
        Phone = phone;
    }

    /// <summary>UUIDv7, generated in the domain (ADR 0017).</summary>
    public Guid Id { get; private set; }

    public string FirstName { get; private set; }

    public string LastName { get; private set; }

    /// <summary>Unique, stored lower-case so uniqueness is case-insensitive.</summary>
    public string Email { get; private set; }

    /// <summary>Empty once the guest is erased.</summary>
    public string Phone { get; private set; }

    /// <summary>F-62 (GDPR Art. 17): when the personal data was anonymised; null while the guest is active.</summary>
    public DateTimeOffset? ErasedAt { get; private set; }

    public bool IsErased => ErasedAt is not null;

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>The placeholder e-mail of an erased guest: unique (keeps the index) and undeliverable (RFC 2606).</summary>
    public static string ErasedEmail(Guid id) => $"erased+{id:N}@invalid.local";

    /// <summary>
    /// F-62, ADR 0015 step 2: anonymises the personal data in place and raises <see cref="GuestErased"/> (ids only).
    /// Bookings and audit keep the guest id (legal obligation). A second call changes nothing.
    /// </summary>
    public void Erase(DateTimeOffset nowUtc, string requestedByRole)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedByRole);
        if (IsErased)
        {
            return;
        }

        FirstName = ErasedFirstName;
        LastName = ErasedLastName;
        Email = ErasedEmail(Id);
        Phone = string.Empty;
        ErasedAt = nowUtc;
        _domainEvents.Add(new GuestErased(Id, nowUtc, requestedByRole));
    }

    /// <summary>Registers a new guest with a fresh UUIDv7 id.</summary>
    public static Guest Register(string firstName, string lastName, string email, string phone) =>
        Create(Guid.CreateVersion7(), firstName, lastName, email, phone);

    /// <summary>Creates a guest with a known id (demo seed data, rehydration in tests).</summary>
    public static Guest Create(Guid id, string firstName, string lastName, string email, string phone)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A guest needs an id.", nameof(id));
        }

        return new Guest(
            id,
            Required(firstName, NameMaxLength, nameof(firstName)),
            Required(lastName, NameMaxLength, nameof(lastName)),
            Required(email, EmailMaxLength, nameof(email)).ToLowerInvariant(),
            Required(phone, PhoneMaxLength, nameof(phone)));
    }

    private static string Required(string value, int maxLength, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        var trimmed = value.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, maxLength, name);
        return trimmed;
    }
}
