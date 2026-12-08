using Booking.Infrastructure.Guests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Booking.Infrastructure.Persistence.Configurations;

internal sealed class ErasedGuestConfiguration : IEntityTypeConfiguration<ErasedGuest>
{
    public void Configure(EntityTypeBuilder<ErasedGuest> builder)
    {
        // No foreign key: the tombstone must survive (and be re-applied to) a restored Guests table.
        builder.ToTable("ErasedGuests");
        builder.HasKey(tombstone => tombstone.GuestId);
        builder.Property(tombstone => tombstone.GuestId).ValueGeneratedNever();
    }
}
