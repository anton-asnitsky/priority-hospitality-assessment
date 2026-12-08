using Microsoft.EntityFrameworkCore;
using Notification.Worker.Domain;

namespace Notification.Worker.Infrastructure.Persistence;

/// <summary>Inbox row (ADR 0006): one per event id and consumer, written in the handler's transaction.</summary>
public sealed class ProcessedMessage
{
    public Guid EventId { get; set; }

    public string Consumer { get; set; } = string.Empty;

    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>
/// Database <c>notification</c> (services.md 6.3, ADR 0002: one database per service). Migrated by
/// <c>notification_migrator</c> (db/scripts/notification.sql); the worker connects as <c>notification_app</c> with DML
/// grants from the migrations (ADR 0018). No e-mail address, name or message text is stored.
/// </summary>
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public const string ConsumerName = "notification";

    public DbSet<SentNotification> Notifications => Set<SentNotification>();

    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<SentNotification>(entity =>
        {
            entity.ToTable("Notifications", table =>
            {
                table.HasCheckConstraint("CK_Notifications_Kind", "\"Kind\" IN ('Confirmation', 'Change', 'Cancellation', 'TierUpgrade')");
                // F-71: a loyalty e-mail is about the member, every other one about a booking.
                table.HasCheckConstraint("CK_Notifications_BookingId", "(\"Kind\" = 'TierUpgrade') = (\"BookingId\" IS NULL)");
                table.HasCheckConstraint("CK_Notifications_Outcome", "\"Outcome\" IN ('Sent', 'SkippedGuestNotFound')");
                table.HasCheckConstraint("CK_Notifications_Languages", "\"Languages\" ~ '^[a-z]{2}(,[a-z]{2})*$'");
            });
            entity.HasKey(n => n.Id);
            entity.Property(n => n.Id).ValueGeneratedNever();
            entity.Property(n => n.EventType).HasMaxLength(64);
            entity.Property(n => n.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(n => n.Outcome).HasConversion<string>().HasMaxLength(32);
            entity.Property(n => n.Languages).HasMaxLength(32);
            entity.HasIndex(n => n.SourceEventId).IsUnique();
            // Erasure (F-62, GuestErased) deletes a guest's rows; the booking history view reads by booking.
            entity.HasIndex(n => n.GuestId);
            entity.HasIndex(n => n.BookingId);
        });

        modelBuilder.Entity<ProcessedMessage>(entity =>
        {
            entity.ToTable("ProcessedMessages");
            entity.HasKey(m => new { m.EventId, m.Consumer });
            entity.Property(m => m.Consumer).HasMaxLength(64);
            // Purge of rows older than the redelivery window (InboxCleanup).
            entity.HasIndex(m => m.ProcessedAt);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> only, as the DDL owner (<c>ConnectionStrings__NotificationMigrator</c>).</summary>
internal sealed class DesignTimeDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<NotificationDbContext>
{
    private const string DevOnlyConnectionString =
        "Host=localhost;Port=5432;Database=notification;Username=notification_migrator;Password=dev-only-notification-migrator";

    public NotificationDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NotificationDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__NotificationMigrator") ?? DevOnlyConnectionString)
            .Options);
}
