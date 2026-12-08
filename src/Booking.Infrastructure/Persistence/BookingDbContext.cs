using Booking.Domain.Guests;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Idempotency;
using Booking.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// EF Core unit of work for the <c>booking</c> database (PostgreSQL, ADR 0002 / 0018).
/// Table and column names keep the C# PascalCase names (quoted identifiers in SQL).
/// </summary>
public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public DbSet<Domain.Hotels.Hotel> Hotels => Set<Domain.Hotels.Hotel>();

    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<Guest> Guests => Set<Guest>();

    public DbSet<BookingEntity> Bookings => Set<BookingEntity>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    /// <summary>F-54: the append-only event store of bookings (ADR 0007).</summary>
    public DbSet<EventStore.StoredEvent> BookingEvents => Set<EventStore.StoredEvent>();

    /// <summary>F-52: integration events waiting for the relay (ADR 0006).</summary>
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>D-08: stored responses of <c>POST /api/bookings</c> per user and <c>Idempotency-Key</c>.</summary>
    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();

    /// <summary>F-62: tombstones of erased guests (ADR 0015).</summary>
    public DbSet<Guests.ErasedGuest> ErasedGuests => Set<Guests.ErasedGuest>();

    /// <summary>F-70: guest room and dietary preferences (1:1 with <see cref="Guests"/>).</summary>
    public DbSet<Domain.Preferences.GuestPreferences> GuestPreferences => Set<Domain.Preferences.GuestPreferences>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BookingDbContext).Assembly);
    }
}
