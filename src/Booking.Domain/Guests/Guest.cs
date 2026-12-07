namespace Booking.Domain.Guests;

/// <summary>A hotel guest (R-12). Names, e-mail and phone are personal data.</summary>
public sealed class Guest
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 32;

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

    public string Phone { get; private set; }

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
