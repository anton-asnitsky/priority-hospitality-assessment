using Booking.Domain.Guests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class GuestConfiguration : IEntityTypeConfiguration<Guest>
{
    public void Configure(EntityTypeBuilder<Guest> builder)
    {
        builder.ToTable("Guests", table =>
        {
            // The domain lower-cases e-mail; the database refuses anything else so uniqueness is case-insensitive.
            table.HasCheckConstraint("CK_Guests_Email_Lowercase", "\"Email\" = lower(\"Email\")");
            // F-62 (ADR 0015): an erased row holds no personal data, whatever wrote it.
            table.HasCheckConstraint(
                "CK_Guests_Erased_Anonymised",
                "\"ErasedAt\" IS NULL OR (\"FirstName\" = 'Erased' AND \"LastName\" = 'Guest' AND \"Phone\" = '' AND \"Email\" = 'erased+' || replace(\"Id\"::text, '-', '') || '@invalid.local')");
        });

        builder.HasKey(guest => guest.Id);
        // UUIDv7 generated in the domain (ADR 0017).
        builder.Property(guest => guest.Id).ValueGeneratedNever();
        builder.Property(guest => guest.FirstName).HasMaxLength(Guest.NameMaxLength).IsRequired();
        builder.Property(guest => guest.LastName).HasMaxLength(Guest.NameMaxLength).IsRequired();
        builder.Property(guest => guest.Email).HasMaxLength(Guest.EmailMaxLength).IsRequired();
        builder.Property(guest => guest.Phone).HasMaxLength(Guest.PhoneMaxLength).IsRequired();

        builder.HasIndex(guest => guest.Email).IsUnique();

        // F-62: domain events go to the event store, audit and outbox (interceptor), not to a column.
        builder.Ignore(guest => guest.DomainEvents);

        builder.HasData(SeedData.Guests);
    }
}
