using Booking.Domain.Preferences;
using Booking.Domain.Rooms;

namespace Booking.UnitTests.Domain;

/// <summary>F-70: preferences are replaced as a whole; dietary restrictions are coded and need consent (T-20, RR-14).</summary>
public class GuestPreferencesDomainTests
{
    private static readonly DateTimeOffset First = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddDays(3);

    [Fact]
    public void Replace_sets_every_value_and_orders_the_codes()
    {
        var preferences = GuestPreferences.Create(Guid.CreateVersion7());

        preferences.Replace(RoomType.Deluxe, FloorPreference.Middle, BedType.Twin, [DietaryRestriction.Kosher, DietaryRestriction.Vegan, DietaryRestriction.Vegan], true, First);

        preferences.RoomType.ShouldBe(RoomType.Deluxe);
        preferences.Floor.ShouldBe(FloorPreference.Middle);
        preferences.BedType.ShouldBe(BedType.Twin);
        preferences.DietaryRestrictions.ShouldBe([DietaryRestriction.Vegan, DietaryRestriction.Kosher]);
        preferences.DietaryConsentAt.ShouldBe(First);
        preferences.UpdatedAt.ShouldBe(First);
        preferences.IsEmpty.ShouldBeFalse();
    }

    [Fact]
    public void Consent_time_is_kept_while_restrictions_stay_and_cleared_with_them()
    {
        var preferences = GuestPreferences.Create(Guid.CreateVersion7());
        preferences.Replace(null, null, null, [DietaryRestriction.Halal], true, First);

        preferences.Replace(null, null, null, [DietaryRestriction.Halal, DietaryRestriction.GlutenFree], true, Later);
        preferences.DietaryConsentAt.ShouldBe(First);

        preferences.Replace(RoomType.Suite, null, null, [], false, Later);
        preferences.DietaryConsentAt.ShouldBeNull();
        preferences.UpdatedAt.ShouldBe(Later);
    }

    [Fact]
    public void Dietary_restrictions_without_consent_or_unknown_values_are_refused()
    {
        var preferences = GuestPreferences.Create(Guid.CreateVersion7());

        Should.Throw<ArgumentException>(() => preferences.Replace(null, null, null, [DietaryRestriction.Vegetarian], false, First));
        Should.Throw<ArgumentOutOfRangeException>(() => preferences.Replace(null, null, null, [(DietaryRestriction)99], true, First));
        Should.Throw<ArgumentOutOfRangeException>(() => preferences.Replace((RoomType)7, null, null, [], false, First));
        preferences.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void A_guest_id_is_required() =>
        Should.Throw<ArgumentException>(() => GuestPreferences.Create(Guid.Empty));
}
