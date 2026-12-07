using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
    {
        builder.ToTable("AuditLog");

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).UseIdentityAlwaysColumn();
        builder.Property(entry => entry.Action).HasMaxLength(32);
        builder.Property(entry => entry.EntityType).HasMaxLength(64);
        builder.Property(entry => entry.EntityId).HasMaxLength(64);
        builder.Property(entry => entry.UserId).HasMaxLength(64);
        builder.Property(entry => entry.Timestamp);
        builder.Property(entry => entry.Changes).HasColumnType("jsonb");
        builder.Property(entry => entry.CorrelationId).HasMaxLength(64);

        // History of one entity, in order.
        builder.HasIndex(entry => new { entry.EntityType, entry.EntityId, entry.Timestamp });
        // F-54: at most one audit row per stored event.
        builder.HasIndex(entry => entry.EventId).IsUnique();
    }
}
