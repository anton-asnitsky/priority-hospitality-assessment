using Analytics.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Analytics.Api.Infrastructure.Persistence;

/// <summary>
/// Database <c>analytics</c> (services.md 6.4, ADR 0002: one database per service). Migrated by <c>analytics_migrator</c>
/// (db/scripts/analytics.sql); analytics-api connects as <c>analytics_app</c> with DML grants from the migrations
/// (ADR 0018). Holds projections only, no personal data: booking facts (no guest id) and the room inventory.
/// </summary>
public sealed class AnalyticsDbContext(DbContextOptions<AnalyticsDbContext> options) : DbContext(options)
{
    public DbSet<BookingFact> BookingFacts => Set<BookingFact>();

    public DbSet<InventoryRoom> RoomInventory => Set<InventoryRoom>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<BookingFact>(entity =>
        {
            entity.ToTable("BookingFacts", table =>
            {
                table.HasCheckConstraint("CK_BookingFacts_Dates", "\"CheckOut\" > \"CheckIn\"");
                table.HasCheckConstraint("CK_BookingFacts_Nights", "\"Nights\" = \"CheckOut\" - \"CheckIn\"");
                table.HasCheckConstraint("CK_BookingFacts_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                table.HasCheckConstraint("CK_BookingFacts_TotalAmount", "\"TotalAmount\" >= 0");
                table.HasCheckConstraint("CK_BookingFacts_StreamVersion", "\"StreamVersion\" >= 1");
                table.HasCheckConstraint("CK_BookingFacts_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint("CK_BookingFacts_HotelId", "\"HotelId\" > 0");
            });
            entity.HasKey(f => f.BookingId);
            entity.Property(f => f.BookingId).ValueGeneratedNever();
            entity.Property(f => f.RoomType).HasMaxLength(16);
            entity.Property(f => f.Currency).HasMaxLength(3).IsFixedLength();
            entity.Property(f => f.TotalAmount).HasPrecision(12, 2);
            // Optimistic concurrency on PostgreSQL's xmin (as booking-api): the UPDATE carries WHERE xmin = <read value>,
            // so two events of one booking handled at once (separate queues) cannot overwrite each other; the loser
            // retries and re-applies its event. No clock involved.
            entity.Property<uint>("xmin").IsRowVersion();
            // Occupancy and revenue read the active stays of one hotel that overlap the range. CheckOut leads, so
            // stays that ended before the range are skipped by the index, not filtered row by row.
            entity.HasIndex(f => new { f.HotelId, f.CheckOut, f.CheckIn })
                .HasFilter("NOT \"Cancelled\"")
                .HasDatabaseName("IX_BookingFacts_ActiveStays");
            // The trend reads bookings and cancellations of one hotel by time.
            entity.HasIndex(f => new { f.HotelId, f.BookedAt });
            entity.HasIndex(f => new { f.HotelId, f.CancelledAt }).HasFilter("\"CancelledAt\" IS NOT NULL");
        });

        modelBuilder.Entity<InventoryRoom>(entity =>
        {
            entity.ToTable("RoomInventory", table =>
            {
                table.HasCheckConstraint("CK_RoomInventory_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                table.HasCheckConstraint("CK_RoomInventory_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
                table.HasCheckConstraint("CK_RoomInventory_HotelId", "\"HotelId\" > 0");
            });
            entity.HasKey(r => r.RoomId);
            entity.Property(r => r.RoomId).ValueGeneratedNever();
            entity.Property(r => r.RoomType).HasMaxLength(16);
            entity.Property(r => r.Status).HasMaxLength(16);
            entity.HasIndex(r => new { r.HotelId, r.RoomType });
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> only, as the DDL owner (<c>ConnectionStrings__AnalyticsMigrator</c>).</summary>
internal sealed class DesignTimeDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<AnalyticsDbContext>
{
    private const string DevOnlyConnectionString =
        "Host=localhost;Port=5432;Database=analytics;Username=analytics_migrator;Password=dev-only-analytics-migrator";

    public AnalyticsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AnalyticsDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsMigrator") ?? DevOnlyConnectionString)
            .Options);
}
