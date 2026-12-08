using Microsoft.EntityFrameworkCore;
using Pricing.Api.Domain;

namespace Pricing.Api.Infrastructure.Persistence;

/// <summary>
/// Database <c>pricing</c> (services.md 6.2, ADR 0002: one database per service). Migrated by <c>pricing_migrator</c>
/// (db/scripts/pricing.sql); pricing-api connects as <c>pricing_app</c> with DML grants from the migrations (ADR 0018).
/// Holds projections only, no personal data: booked stays (no guest id, no amount), the room inventory and the members'
/// tiers (a random guest id and a tier, F-71).
/// </summary>
public sealed class PricingDbContext(DbContextOptions<PricingDbContext> options) : DbContext(options)
{
    public DbSet<BookedStay> BookedStays => Set<BookedStay>();

    public DbSet<InventoryRoom> RoomInventory => Set<InventoryRoom>();

    public DbSet<MemberTier> MemberTiers => Set<MemberTier>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<BookedStay>(entity =>
        {
            entity.ToTable("BookedStays", table =>
            {
                table.HasCheckConstraint("CK_BookedStays_Dates", "\"CheckOut\" > \"CheckIn\"");
                table.HasCheckConstraint("CK_BookedStays_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                table.HasCheckConstraint("CK_BookedStays_StreamVersion", "\"StreamVersion\" >= 1");
            });
            entity.HasKey(s => s.BookingId);
            entity.Property(s => s.BookingId).ValueGeneratedNever();
            entity.Property(s => s.RoomType).HasMaxLength(16);
            // Optimistic concurrency: the UPDATE carries WHERE "StreamVersion" = <read value>, so two events of one
            // booking handled at once (separate queues) cannot overwrite each other; the loser retries and is dropped
            // as stale by BookedStay.Apply if the winner was newer.
            entity.Property(s => s.StreamVersion).IsConcurrencyToken();
            // Occupancy reads overlapping active stays of one hotel and type; cancelled rows are only tombstones.
            entity.HasIndex(s => new { s.HotelId, s.RoomType, s.CheckIn, s.CheckOut })
                .HasFilter("NOT \"Cancelled\"")
                .HasDatabaseName("IX_BookedStays_Active");
            // Purge of past stays (StayCleanup).
            entity.HasIndex(s => s.CheckOut);
        });

        modelBuilder.Entity<InventoryRoom>(entity =>
        {
            entity.ToTable("RoomInventory", table =>
            {
                table.HasCheckConstraint("CK_RoomInventory_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                table.HasCheckConstraint("CK_RoomInventory_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
            });
            entity.HasKey(r => r.RoomId);
            entity.Property(r => r.RoomId).ValueGeneratedNever();
            entity.Property(r => r.RoomType).HasMaxLength(16);
            entity.Property(r => r.Status).HasMaxLength(16);
            entity.HasIndex(r => new { r.HotelId, r.RoomType });
        });

        modelBuilder.Entity<MemberTier>(entity =>
        {
            entity.ToTable("MemberTiers", table =>
            {
                table.HasCheckConstraint("CK_MemberTiers_Tier", "\"Tier\" IS NULL OR \"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                // Version 0 only for a tombstone written before any tier event.
                table.HasCheckConstraint("CK_MemberTiers_StreamVersion", "\"StreamVersion\" >= 1 OR (\"Erased\" AND \"StreamVersion\" = 0)");
                // A tombstone holds no tier (GuestErased).
                table.HasCheckConstraint("CK_MemberTiers_Erased", "NOT \"Erased\" OR \"Tier\" IS NULL");
            });
            entity.HasKey(m => m.GuestId);
            entity.Property(m => m.GuestId).ValueGeneratedNever();
            entity.Property(m => m.Tier).HasMaxLength(16);
            // Optimistic concurrency, as for BookedStays: a tier event and the erasure (separate queues) handled at once
            // cannot overwrite each other. The UPDATE carries both original values; the loser retries and re-reads.
            entity.Property(m => m.StreamVersion).IsConcurrencyToken();
            entity.Property(m => m.Erased).IsConcurrencyToken();
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> only, as the DDL owner (<c>ConnectionStrings__PricingMigrator</c>).</summary>
internal sealed class DesignTimeDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<PricingDbContext>
{
    private const string DevOnlyConnectionString =
        "Host=localhost;Port=5432;Database=pricing;Username=pricing_migrator;Password=dev-only-pricing-migrator";

    public PricingDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PricingDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__PricingMigrator") ?? DevOnlyConnectionString)
            .Options);
}
