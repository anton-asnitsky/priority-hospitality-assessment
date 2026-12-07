using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Booking.Infrastructure.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only. Migrations are applied as the DDL owner <c>booking_migrator</c>
/// (ADR 0018); the connection string comes from <c>ConnectionStrings__BookingMigrator</c>, with a
/// dev-only default for the local compose database.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BookingDbContext>
{
    private const string DevOnlyConnectionString =
        "Host=localhost;Port=5432;Database=booking;Username=booking_migrator;Password=dev-only-booking-migrator";

    public BookingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__BookingMigrator") ?? DevOnlyConnectionString;
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new BookingDbContext(options);
    }
}
