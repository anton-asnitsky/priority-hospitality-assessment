using Booking.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).UseIdentityAlwaysColumn();
        builder.Property(message => message.EventType).HasMaxLength(64);
        builder.Property(message => message.RoutingKey).HasMaxLength(128);
        builder.Property(message => message.Payload).HasColumnType("jsonb");
        builder.Property(message => message.Headers).HasColumnType("jsonb");
        builder.Property(message => message.LastError).HasMaxLength(512);

        builder.HasIndex(message => message.EventId).IsUnique();
        // outbox_claim: the pending rows, oldest first. Small: published rows leave it.
        builder.HasIndex(message => new { message.NextAttemptAt, message.Id })
            .HasDatabaseName("IX_OutboxMessages_Pending")
            .HasFilter("\"PublishedAt\" IS NULL");
        // Retention clean-up of published rows.
        builder.HasIndex(message => message.PublishedAt)
            .HasDatabaseName("IX_OutboxMessages_PublishedAt")
            .HasFilter("\"PublishedAt\" IS NOT NULL");
    }
}
