using Booking.Domain.Hotels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

/// <summary>F-72 (B-10): the hotel catalogue, reference data seeded by migrations like <c>Rooms</c>.</summary>
internal sealed class HotelConfiguration : IEntityTypeConfiguration<Hotel>
{
    public void Configure(EntityTypeBuilder<Hotel> builder)
    {
        builder.ToTable("Hotels", table =>
        {
            table.HasCheckConstraint("CK_Hotels_Id", "\"Id\" > 0");
            // An IANA id such as Asia/Jerusalem or UTC; the API checks that the runtime knows it (HotelDirectory).
            table.HasCheckConstraint("CK_Hotels_TimeZone", "\"TimeZone\" ~ '^[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+)*$'");
        });

        builder.HasKey(hotel => hotel.Id);
        // Ids are assigned by the seed, not generated (ADR 0017: hotels keep small integer ids).
        builder.Property(hotel => hotel.Id).ValueGeneratedNever();
        builder.Property(hotel => hotel.Name).HasMaxLength(Hotel.NameMaxLength).IsRequired();
        builder.Property(hotel => hotel.City).HasMaxLength(Hotel.CityMaxLength).IsRequired();
        builder.Property(hotel => hotel.TimeZone).HasMaxLength(Hotel.TimeZoneMaxLength).IsRequired();
        builder.HasIndex(hotel => hotel.Name).IsUnique();

        builder.HasData(SeedData.Hotels);
    }
}
