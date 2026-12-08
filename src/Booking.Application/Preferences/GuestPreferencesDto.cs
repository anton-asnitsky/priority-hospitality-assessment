using Booking.Domain.Preferences;
using Booking.Domain.Rooms;

namespace Booking.Application.Preferences;

/// <summary>
/// OpenAPI <c>GuestPreferences</c> (F-70). Every field null or empty when the guest has saved nothing;
/// <see cref="UpdatedAt"/> is null then too.
/// </summary>
public sealed record GuestPreferencesDto(
    Guid GuestId,
    RoomType? RoomType,
    FloorPreference? Floor,
    BedType? BedType,
    IReadOnlyList<DietaryRestriction> DietaryRestrictions,
    DateTimeOffset? DietaryConsentAt,
    DateTimeOffset? UpdatedAt)
{
    public static GuestPreferencesDto Empty(Guid guestId) => new(guestId, null, null, null, [], null, null);

    public static GuestPreferencesDto From(GuestPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return new GuestPreferencesDto(
            preferences.GuestId,
            preferences.RoomType,
            preferences.Floor,
            preferences.BedType,
            preferences.DietaryRestrictions,
            preferences.DietaryConsentAt,
            preferences.UpdatedAt);
    }
}

/// <summary>Errors of the preferences use cases (ADR 0014, D-04: another guest's data is 403, unknown 404).</summary>
public static class PreferencesErrors
{
    /// <summary>Dietary restrictions are special-category data: kept only with explicit consent (T-20, RR-14).</summary>
    public const string ConsentRequiredCode = "consent_required";
}
