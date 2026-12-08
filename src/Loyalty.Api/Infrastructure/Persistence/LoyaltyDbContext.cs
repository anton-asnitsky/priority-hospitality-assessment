using Loyalty.Api.Domain;
using Loyalty.Api.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Loyalty.Api.Infrastructure.Persistence;

/// <summary>
/// Database <c>loyalty</c> (services.md 6.5, ADR 0002: one database per service). Migrated by <c>loyalty_migrator</c>
/// (db/scripts/loyalty.sql); loyalty-api connects as <c>loyalty_app</c> with the grants from the migrations (ADR 0018).
/// Ids, points, dates, a role and coded reasons only: the guest id is the pseudonymous id booking-api keeps after an
/// erasure, and no name, e-mail or free text is stored.
/// </summary>
public sealed class LoyaltyDbContext(DbContextOptions<LoyaltyDbContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();

    public DbSet<LedgerEntry> PointsLedger => Set<LedgerEntry>();

    public DbSet<BookingAccrual> BookingAccruals => Set<BookingAccrual>();

    public DbSet<TierRule> TierRules => Set<TierRule>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<TierRule>(entity =>
        {
            entity.ToTable("TierRules", table =>
            {
                table.HasCheckConstraint("CK_TierRules_Tier", "\"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                table.HasCheckConstraint("CK_TierRules_Rank", "\"Rank\" >= 1");
                table.HasCheckConstraint("CK_TierRules_MinPoints", "\"MinPoints\" > 0");
                table.HasCheckConstraint("CK_TierRules_DiscountPercent", "\"DiscountPercent\" >= 0 AND \"DiscountPercent\" <= 50");
            });
            entity.HasKey(r => r.Tier);
            entity.Property(r => r.Tier).HasMaxLength(16);
            entity.Property(r => r.DiscountPercent).HasPrecision(5, 2);
            entity.HasIndex(r => r.Rank).IsUnique();
            entity.HasIndex(r => r.MinPoints).IsUnique();
            entity.HasData(Tiers.Defaults);
        });

        modelBuilder.Entity<Member>(entity =>
        {
            entity.ToTable("Members", table =>
            {
                table.HasCheckConstraint("CK_Members_Tier", "\"Tier\" IS NULL OR \"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                table.HasCheckConstraint("CK_Members_PendingPoints", "\"PendingPoints\" >= 0");
                table.HasCheckConstraint("CK_Members_StreamVersion", "\"StreamVersion\" >= 0");
                // ADR 0015: an erased member holds no tier and nothing pending.
                table.HasCheckConstraint("CK_Members_Erased", "\"ErasedAt\" IS NULL OR (\"Tier\" IS NULL AND \"PendingPoints\" = 0 AND \"NextPostingOn\" IS NULL)");
            });
            entity.HasKey(m => m.GuestId);
            entity.Property(m => m.GuestId).ValueGeneratedNever();
            entity.Property(m => m.Tier).HasMaxLength(16);
            entity.Ignore(m => m.Erased);
            // Two events of one guest (separate queues) or an event and the posting job: the UPDATE carries
            // WHERE xmin = <read value>, so the loser retries on fresh balances instead of overwriting them.
            entity.Property<uint>("xmin").IsRowVersion();
            // The posting job: members with points pending until a day that has come.
            entity.HasIndex(m => m.NextPostingOn)
                .HasFilter("\"NextPostingOn\" IS NOT NULL")
                .HasDatabaseName("IX_Members_NextPostingOn");
        });

        modelBuilder.Entity<BookingAccrual>(entity =>
        {
            entity.ToTable("BookingAccruals", table =>
            {
                table.HasCheckConstraint("CK_BookingAccruals_Points", "\"Points\" >= 0");
                table.HasCheckConstraint("CK_BookingAccruals_Cancelled", "NOT \"Cancelled\" OR \"Points\" = 0");
                table.HasCheckConstraint("CK_BookingAccruals_StreamVersion", "\"StreamVersion\" >= 1");
                table.HasCheckConstraint("CK_BookingAccruals_HotelId", "\"HotelId\" > 0");
            });
            entity.HasKey(a => a.BookingId);
            entity.Property(a => a.BookingId).ValueGeneratedNever();
            entity.Property<uint>("xmin").IsRowVersion();
            entity.HasIndex(a => a.GuestId);
        });

        modelBuilder.Entity<LedgerEntry>(entity =>
        {
            entity.ToTable("PointsLedger", table =>
            {
                table.HasCheckConstraint("CK_PointsLedger_Kind", "\"Kind\" IN ('Earn', 'Adjust', 'Reverse', 'Manual')");
                table.HasCheckConstraint("CK_PointsLedger_Points", "\"Points\" <> 0");
                // A booking entry names its booking; a manual one names a reason code and the Admin role instead.
                table.HasCheckConstraint("CK_PointsLedger_Source",
                    "(\"Kind\" = 'Manual' AND \"BookingId\" IS NULL AND \"ReasonCode\" IN ('Goodwill', 'Correction') AND \"ActorRole\" = 'Admin') "
                    + "OR (\"Kind\" <> 'Manual' AND \"BookingId\" IS NOT NULL AND \"ReasonCode\" IS NULL AND \"ActorRole\" IS NULL)");
            });
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).UseIdentityAlwaysColumn();
            entity.Property(e => e.Kind).HasMaxLength(16);
            entity.Property(e => e.ReasonCode).HasMaxLength(16);
            entity.Property(e => e.ActorRole).HasMaxLength(16);
            // Idempotency: one entry per booking event, so a redelivery can never credit twice.
            entity.HasIndex(e => e.SourceEventId).IsUnique();
            // A member's ledger, newest first.
            entity.HasIndex(e => new { e.GuestId, e.Id });
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("OutboxMessages");
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Id).UseIdentityAlwaysColumn();
            entity.Property(message => message.EventType).HasMaxLength(64);
            entity.Property(message => message.RoutingKey).HasMaxLength(128);
            entity.Property(message => message.Payload).HasColumnType("jsonb");
            entity.Property(message => message.Headers).HasColumnType("jsonb");
            entity.Property(message => message.LastError).HasMaxLength(512);
            entity.HasIndex(message => message.EventId).IsUnique();
            // outbox_claim: the pending rows, oldest first. Small: published rows leave it.
            entity.HasIndex(message => new { message.NextAttemptAt, message.Id })
                .HasDatabaseName("IX_OutboxMessages_Pending")
                .HasFilter("\"PublishedAt\" IS NULL");
            // Retention clean-up of published rows.
            entity.HasIndex(message => message.PublishedAt)
                .HasDatabaseName("IX_OutboxMessages_PublishedAt")
                .HasFilter("\"PublishedAt\" IS NOT NULL");
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> only, as the DDL owner (<c>ConnectionStrings__LoyaltyMigrator</c>).</summary>
internal sealed class DesignTimeDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<LoyaltyDbContext>
{
    private const string DevOnlyConnectionString =
        "Host=localhost;Port=5432;Database=loyalty;Username=loyalty_migrator;Password=dev-only-loyalty-migrator";

    public LoyaltyDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<LoyaltyDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__LoyaltyMigrator") ?? DevOnlyConnectionString)
            .Options);
}
