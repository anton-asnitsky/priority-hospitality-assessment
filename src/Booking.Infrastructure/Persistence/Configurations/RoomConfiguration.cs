using Booking.Domain.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("Rooms", table =>
        {
            table.HasCheckConstraint("CK_Rooms_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
            table.HasCheckConstraint("CK_Rooms_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
        });

        builder.HasKey(room => room.Id);
        // Inventory ids are assigned by the seed, not generated (ADR 0017: rooms keep small integer ids).
        builder.Property(room => room.Id).ValueGeneratedNever();
        builder.Property(room => room.RoomNumber).HasMaxLength(Room.RoomNumberMaxLength).IsRequired();
        builder.Property(room => room.RoomType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(room => room.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(room => room.HotelId).HasDefaultValue(Room.DefaultHotelId);
        builder.Ignore(room => room.IsBookable);

        // Unique per hotel; one hotel until M7.
        builder.HasIndex(room => new { room.HotelId, room.RoomNumber }).IsUnique();

        builder.HasData(SeedData.Rooms);
    }
}
