using Booking.Domain.Guests;
using Booking.Domain.Preferences;
using Booking.Domain.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Booking.Infrastructure.Persistence.Configurations;

/// <summary>
/// F-70 (B-08): <c>GuestPreferences</c>, 1:1 with <c>Guests</c>. Every value is a code checked by the database as well
/// as the API, so no free text (RR-14 condition) can be stored whatever writes the row.
/// </summary>
internal sealed class GuestPreferencesConfiguration : IEntityTypeConfiguration<GuestPreferences>
{
    private static readonly ValueConverter<DietaryRestriction[], string[]> DietaryConverter = new(
        codes => codes.Select(code => code.ToString()).ToArray(),
        names => names.Select(Enum.Parse<DietaryRestriction>).ToArray());

    private static readonly ValueComparer<DietaryRestriction[]> DietaryComparer = new(
        (left, right) => left!.SequenceEqual(right!),
        codes => codes.Aggregate(0, (hash, code) => HashCode.Combine(hash, code)),
        codes => codes.ToArray());

    public void Configure(EntityTypeBuilder<GuestPreferences> builder)
    {
        builder.ToTable("GuestPreferences", table =>
        {
            table.HasCheckConstraint("CK_GuestPreferences_RoomType", $"\"RoomType\" IS NULL OR \"RoomType\" IN ({Codes<RoomType>()})");
            table.HasCheckConstraint("CK_GuestPreferences_Floor", $"\"Floor\" IS NULL OR \"Floor\" IN ({Codes<FloorPreference>()})");
            table.HasCheckConstraint("CK_GuestPreferences_BedType", $"\"BedType\" IS NULL OR \"BedType\" IN ({Codes<BedType>()})");
            // RR-14 condition: the closed list only, never free text.
            table.HasCheckConstraint(
                "CK_GuestPreferences_Dietary_Codes",
                $"\"DietaryRestrictions\" <@ ARRAY[{Codes<DietaryRestriction>()}]::text[] AND array_position(\"DietaryRestrictions\", NULL) IS NULL");
            // Special-category data is kept only with explicit consent (T-20), and a consent time only with data to
            // consent to (data minimisation, DBA review). Repeated codes are removed by the domain, not checked here.
            table.HasCheckConstraint(
                "CK_GuestPreferences_Dietary_Consent",
                "(cardinality(\"DietaryRestrictions\") = 0) = (\"DietaryConsentAt\" IS NULL)");
        });

        builder.HasKey(preferences => preferences.GuestId);
        builder.Property(preferences => preferences.GuestId).ValueGeneratedNever();
        builder.HasOne<Guest>().WithOne().HasForeignKey<GuestPreferences>(preferences => preferences.GuestId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(preferences => preferences.RoomType).HasConversion<string>().HasMaxLength(20);
        builder.Property(preferences => preferences.Floor).HasConversion<string>().HasMaxLength(20);
        builder.Property(preferences => preferences.BedType).HasConversion<string>().HasMaxLength(20);
        builder.Property(preferences => preferences.DietaryRestrictions)
            .HasConversion(DietaryConverter, DietaryComparer)
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(preferences => preferences.DietaryConsentAt);
        builder.Property(preferences => preferences.UpdatedAt).IsRequired();

        builder.Ignore(preferences => preferences.IsEmpty);
    }

    private static string Codes<TEnum>()
        where TEnum : struct, Enum => string.Join(", ", Enum.GetNames<TEnum>().Select(name => $"'{name}'"));
}
