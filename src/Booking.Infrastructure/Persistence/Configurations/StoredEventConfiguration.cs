using Booking.Infrastructure.EventStore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class StoredEventConfiguration : IEntityTypeConfiguration<StoredEvent>
{
    public void Configure(EntityTypeBuilder<StoredEvent> builder)
    {
        builder.ToTable("BookingEvents", table =>
        {
            table.HasCheckConstraint("CK_BookingEvents_StreamVersion", "\"StreamVersion\" >= 1");
            table.HasCheckConstraint("CK_BookingEvents_EventVersion", "\"EventVersion\" >= 1");
        });

        builder.HasKey(e => e.GlobalPosition);
        builder.Property(e => e.GlobalPosition).UseIdentityAlwaysColumn();
        builder.Property(e => e.StreamId).HasMaxLength(64);
        builder.Property(e => e.EventType).HasMaxLength(64);
        builder.Property(e => e.Data).HasColumnType("jsonb");
        builder.Property(e => e.Metadata).HasColumnType("jsonb");

        // One event per stream position: a concurrent writer of the same booking fails here (ADR 0007).
        builder.HasIndex(e => new { e.StreamId, e.StreamVersion }).IsUnique();
        builder.HasIndex(e => e.EventId).IsUnique();
    }
}
