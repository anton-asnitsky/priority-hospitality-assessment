using Booking.Infrastructure.ReadModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class RoomNightOccupancyConfiguration : IEntityTypeConfiguration<RoomNightOccupancy>
{
    public void Configure(EntityTypeBuilder<RoomNightOccupancy> builder)
    {
        builder.ToTable("RoomNightOccupancy", ReadModelNames.Schema);

        // Availability probes (RoomId, Night range); the key also refuses a second booking of a room-night.
        builder.HasKey(o => new { o.RoomId, o.Night }).HasName(ReadModelNames.OccupancyKey);
        builder.Property(o => o.RoomId).ValueGeneratedNever();
        // A change or cancellation replaces the nights of one booking.
        builder.HasIndex(o => o.BookingId);
        // Only nights of a real booking: a stolen runtime credential cannot sell a room out with invented rows.
        builder.HasOne<BookingEntity>().WithMany().HasForeignKey(o => o.BookingId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class GuestBookingHistoryConfiguration : IEntityTypeConfiguration<GuestBookingHistory>
{
    public void Configure(EntityTypeBuilder<GuestBookingHistory> builder)
    {
        builder.ToTable("GuestBookingHistory", ReadModelNames.Schema, table =>
        {
            table.HasCheckConstraint("CK_GuestBookingHistory_Nights", "\"Nights\" >= 1");
            table.HasCheckConstraint(
                "CK_GuestBookingHistory_Status", "\"Status\" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')");
        });

        builder.HasKey(h => h.BookingId);
        builder.Property(h => h.BookingId).ValueGeneratedNever();
        builder.Property(h => h.RoomNumber).HasMaxLength(Domain.Rooms.Room.RoomNumberMaxLength).IsRequired();
        builder.Property(h => h.RoomType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(h => h.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(h => h.TotalAmount).HasPrecision(10, 2);

        // GET /api/guests/{id}/bookings: newest check-in first, id as the tie-breaker, optionally one status.
        builder.HasIndex(h => new { h.GuestId, h.CheckIn, h.BookingId }).IsDescending(false, true, true);
        builder.HasIndex(h => new { h.GuestId, h.Status, h.CheckIn, h.BookingId }).IsDescending(false, false, true, true);
        builder.HasOne<BookingEntity>().WithOne().HasForeignKey<GuestBookingHistory>(h => h.BookingId).OnDelete(DeleteBehavior.Restrict);
    }
}
