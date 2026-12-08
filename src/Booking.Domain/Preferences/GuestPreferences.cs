using Booking.Domain.Rooms;

namespace Booking.Domain.Preferences;

/// <summary>
/// F-70 (B-08): a guest's room and dietary preferences, one row per guest (the preferences module of Booking,
/// services.md 6.6). Dietary restrictions are special-category data (GDPR Art. 9, threat model T-20, RR-14): coded
/// values only, kept only with the guest's explicit consent, never in events, logs or caches.
/// </summary>
public sealed class GuestPreferences
{
    /// <summary>Every code once at most.</summary>
    public static readonly int MaxDietaryRestrictions = Enum.GetValues<DietaryRestriction>().Length;

    private GuestPreferences()
    {
        DietaryRestrictions = [];
    }

    private GuestPreferences(Guid guestId)
        : this()
    {
        GuestId = guestId;
    }

    /// <summary>The guest these preferences belong to (primary key, 1:1 with <c>Guests</c>).</summary>
    public Guid GuestId { get; private set; }

    /// <summary>Null: no preference.</summary>
    public RoomType? RoomType { get; private set; }

    public FloorPreference? Floor { get; private set; }

    public BedType? BedType { get; private set; }

    /// <summary>Distinct coded values in a stable order (the enum order); empty when none.</summary>
    public DietaryRestriction[] DietaryRestrictions { get; private set; }

    /// <summary>When the guest consented to keeping their dietary restrictions; null when none are kept.</summary>
    public DateTimeOffset? DietaryConsentAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>True when nothing is set: the row can be deleted rather than kept empty.</summary>
    public bool IsEmpty => RoomType is null && Floor is null && BedType is null && DietaryRestrictions.Length == 0;

    public static GuestPreferences Create(Guid guestId)
    {
        if (guestId == Guid.Empty)
        {
            throw new ArgumentException("Preferences need a guest id.", nameof(guestId));
        }

        return new GuestPreferences(guestId);
    }

    /// <summary>
    /// Replaces every preference (PUT semantics). Dietary restrictions are kept only with consent: the first time
    /// they are saved the consent time is recorded, and clearing them clears the consent too.
    /// </summary>
    /// <exception cref="ArgumentException">Dietary restrictions without consent, or an undefined value.</exception>
    public void Replace(
        RoomType? roomType,
        FloorPreference? floor,
        BedType? bedType,
        IEnumerable<DietaryRestriction> dietaryRestrictions,
        bool dietaryConsent,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(dietaryRestrictions);
        Defined(roomType, nameof(roomType));
        Defined(floor, nameof(floor));
        Defined(bedType, nameof(bedType));

        var dietary = dietaryRestrictions.Distinct().Order().ToArray();
        foreach (var code in dietary)
        {
            Defined<DietaryRestriction>(code, nameof(dietaryRestrictions));
        }

        if (dietary.Length > 0 && !dietaryConsent)
        {
            throw new ArgumentException("Dietary restrictions are kept only with the guest's consent.", nameof(dietaryConsent));
        }

        RoomType = roomType;
        Floor = floor;
        BedType = bedType;
        DietaryRestrictions = dietary;
        DietaryConsentAt = dietary.Length == 0 ? null : DietaryConsentAt ?? nowUtc;
        UpdatedAt = nowUtc;
    }

    private static void Defined<TEnum>(TEnum? value, string name)
        where TEnum : struct, Enum
    {
        if (value is { } v && !Enum.IsDefined(v))
        {
            throw new ArgumentOutOfRangeException(name, v, "Unknown value.");
        }
    }
}

/// <summary>Preferred floor band. Stored as text.</summary>
public enum FloorPreference
{
    Low,
    Middle,
    High,
}

/// <summary>Preferred bed configuration. Stored as text.</summary>
public enum BedType
{
    King,
    Queen,
    Twin,
}

/// <summary>
/// The closed list of dietary codes (RR-14 condition: no free text). Stored as text; the database refuses any other
/// value (<c>CK_GuestPreferences_Dietary_Codes</c>).
/// </summary>
public enum DietaryRestriction
{
    Vegetarian,
    Vegan,
    GlutenFree,
    LactoseFree,
    NutAllergy,
    ShellfishAllergy,
    Halal,
    Kosher,
}
