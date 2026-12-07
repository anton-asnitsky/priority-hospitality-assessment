using Booking.Domain.Guests;
using Booking.Domain.Rooms;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// EF Core unit of work for the <c>booking</c> database (PostgreSQL, ADR 0002 / 0018).
/// Table and column names keep the C# PascalCase names (quoted identifiers in SQL).
/// </summary>
public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<Guest> Guests => Set<Guest>();

    public DbSet<BookingEntity> Bookings => Set<BookingEntity>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BookingDbContext).Assembly);
    }
}
