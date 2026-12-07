using Booking.Domain.Guests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class GuestConfiguration : IEntityTypeConfiguration<Guest>
{
    public void Configure(EntityTypeBuilder<Guest> builder)
    {
        builder.ToTable("Guests", table =>
            // The domain lower-cases e-mail; the database refuses anything else so uniqueness is case-insensitive.
            table.HasCheckConstraint("CK_Guests_Email_Lowercase", "\"Email\" = lower(\"Email\")"));

        builder.HasKey(guest => guest.Id);
        // UUIDv7 generated in the domain (ADR 0017).
        builder.Property(guest => guest.Id).ValueGeneratedNever();
        builder.Property(guest => guest.FirstName).HasMaxLength(Guest.NameMaxLength).IsRequired();
        builder.Property(guest => guest.LastName).HasMaxLength(Guest.NameMaxLength).IsRequired();
        builder.Property(guest => guest.Email).HasMaxLength(Guest.EmailMaxLength).IsRequired();
        builder.Property(guest => guest.Phone).HasMaxLength(Guest.PhoneMaxLength).IsRequired();

        builder.HasIndex(guest => guest.Email).IsUnique();

        builder.HasData(SeedData.Guests);
    }
}
