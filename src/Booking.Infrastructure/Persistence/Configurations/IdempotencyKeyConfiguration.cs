using Booking.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.ToTable("IdempotencyKeys", table =>
        {
            table.HasCheckConstraint("CK_IdempotencyKeys_RequestHash", "\"RequestHash\" ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint("CK_IdempotencyKeys_ResponseStatus", "\"ResponseStatus\" BETWEEN 200 AND 299");
            table.HasCheckConstraint("CK_IdempotencyKeys_Lifetime", "\"ExpiresAt\" > \"CreatedAt\"");
        });

        builder.HasKey(entry => new { entry.UserId, entry.Key });
        builder.Property(entry => entry.RequestHash).HasMaxLength(64).IsFixedLength();
        builder.Property(entry => entry.ResponseBody).HasColumnType("jsonb");

        // Retention clean-up of expired keys.
        builder.HasIndex(entry => entry.ExpiresAt);
    }
}
