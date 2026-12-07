using Booking.Infrastructure.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Booking.IntegrationTests.Persistence;

/// <summary>
/// Real PostgreSQL 18 (never the EF InMemory provider) set up like compose: the same image and the
/// same db/init script create the roles, migrations run as <c>booking_migrator</c>, and tests act as
/// the runtime role <c>booking_app</c> so a missing grant fails the build (ADR 0018 rule 8).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string MigratorPassword = "test-only-migrator";
    private const string AppPassword = "test-only-app";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithUsername("postgres")
        .WithPassword("test-only-postgres")
        .WithDatabase("postgres")
        .WithEnvironment("BOOKING_MIGRATOR_PASSWORD", MigratorPassword)
        .WithEnvironment("BOOKING_DB_PASSWORD", AppPassword)
        .WithResourceMapping(
            File.ReadAllBytes(Path.Combine(RepositoryRoot(), "db", "init", "01-create-databases.sh")),
            FilePath.Of("/docker-entrypoint-initdb.d/01-create-databases.sh"),
            0,
            0,
            Unix.FileMode755)
        .Build();

    public string MigratorConnectionString => ConnectionString("booking_migrator", MigratorPassword);

    public string AppConnectionString => ConnectionString("booking_app", AppPassword);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Context as the runtime role, as booking-api connects.</summary>
    public BookingDbContext CreateAppContext() => CreateContext(AppConnectionString);

    /// <summary>Context as the DDL owner, as the migrate step connects.</summary>
    public BookingDbContext CreateMigratorContext() => CreateContext(MigratorConnectionString);

    private static BookingDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connectionString).Options);

    private string ConnectionString(string username, string password) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = "booking",
            Username = username,
            Password = password,
        }.ConnectionString;

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Booking.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (Booking.slnx) not found.");
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresTestGroup : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}
