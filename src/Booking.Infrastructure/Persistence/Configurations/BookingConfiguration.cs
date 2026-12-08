using Booking.Domain.Bookings;
using Booking.Domain.Guests;
using Booking.Domain.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class BookingConfiguration : IEntityTypeConfiguration<BookingEntity>
{
    /// <summary>Shadow property mapped to the PostgreSQL <c>xmin</c> system column (lost-update protection, ADR 0005).</summary>
    public const string ConcurrencyToken = "Version";

    public void Configure(EntityTypeBuilder<BookingEntity> builder)
    {
        builder.ToTable("Bookings", table =>
        {
            table.HasCheckConstraint("CK_Bookings_Dates", "\"CheckOut\" > \"CheckIn\"");
            table.HasCheckConstraint("CK_Bookings_Status", "\"Status\" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')");
            table.HasCheckConstraint("CK_Bookings_TotalAmount", "\"TotalAmount\" >= 0");
            table.HasCheckConstraint("CK_Bookings_PriceSource", "\"PriceSource\" IN ('Static', 'PricingService', 'Fallback')");
        });

        builder.HasKey(booking => booking.Id);
        // UUIDv7 generated in the domain (ADR 0017).
        builder.Property(booking => booking.Id).ValueGeneratedNever();
        // Calendar dates in the hotel's time zone, no time part (D-09).
        builder.Property(booking => booking.CheckIn).HasColumnType("date");
        builder.Property(booking => booking.CheckOut).HasColumnType("date");
        builder.Property(booking => booking.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(booking => booking.TotalAmount).HasPrecision(10, 2);
        // ADR 0008: where the total came from. Bookings made before F-53 were all priced at the static rate.
        builder.Property(booking => booking.PriceSource).HasConversion<string>().HasMaxLength(16).HasDefaultValue(PriceSource.Static).IsRequired();
        builder.Property(booking => booking.HotelId).HasDefaultValue(Room.DefaultHotelId);
        // timestamptz, always UTC (D-09).
        builder.Property(booking => booking.CreatedAt);
        builder.Property(booking => booking.UpdatedAt);
        builder.Property<uint>(ConcurrencyToken).IsRowVersion();
        builder.Ignore(booking => booking.Stay);
        builder.Ignore(booking => booking.DomainEvents);

        builder.HasOne<Guest>().WithMany().HasForeignKey(booking => booking.GuestId).OnDelete(DeleteBehavior.Restrict);
        // F-72: (RoomId, HotelId) references the room with its hotel, so the database refuses a booking whose hotel is
        // not its room's; the hotel itself is reached through the room (Rooms.HotelId references Hotels).
        builder.HasOne<Room>().WithMany()
            .HasForeignKey(booking => new { booking.RoomId, booking.HotelId })
            .HasPrincipalKey(room => new { room.Id, room.HotelId })
            .HasConstraintName("FK_Bookings_Rooms_RoomId_HotelId")
            .OnDelete(DeleteBehavior.Restrict);

        // Guest history (R-10), newest stays first.
        builder.HasIndex(booking => new { booking.GuestId, booking.CheckIn });
        // Overlap checks per room use the exclusion constraint's GiST index (EX_Bookings_Room_NoOverlap,
        // created in the migration); EF Core adds a B-tree index for the RoomId foreign key by convention.
    }
}
