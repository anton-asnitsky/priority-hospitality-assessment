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
public class PostgresFixture : IAsyncLifetime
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

    private readonly bool _useSqlScript;

    public PostgresFixture()
        : this(useSqlScript: false)
    {
    }

    /// <param name="useSqlScript">Create the schema with <c>db/scripts/booking.sql</c> instead of EF Core's migrator (F-34).</param>
    protected PostgresFixture(bool useSqlScript) => _useSqlScript = useSqlScript;

    /// <summary>The committed idempotent script generated from the migrations (<c>db/generate-script.sh</c>).</summary>
    public static string SqlScriptPath => Path.Combine(RepositoryRoot(), "db", "scripts", "booking.sql");

    public string MigratorConnectionString => ConnectionString("booking_migrator", MigratorPassword);

    public string AppConnectionString => ConnectionString("booking_app", AppPassword);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        if (_useSqlScript)
        {
            await ApplySqlScriptAsync(CancellationToken.None);
            return;
        }

        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A new database without any schema that <c>booking_app</c> may connect to, created as the superuser.
    /// Returns its <c>booking_app</c> connection string.
    /// </summary>
    public async Task<string> CreateEmptyDatabaseAsync(string name, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        var identifier = new NpgsqlCommandBuilder().QuoteIdentifier(name);
        // One statement per command: CREATE DATABASE cannot run inside the implicit transaction of a batch.
        foreach (var sql in new[]
        {
            $"DROP DATABASE IF EXISTS {identifier}",
            $"CREATE DATABASE {identifier}",
            $"GRANT CONNECT ON DATABASE {identifier} TO booking_app",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        return new NpgsqlConnectionStringBuilder(AppConnectionString) { Database = name }.ConnectionString;
    }

    /// <summary>
    /// A new database set up like <c>booking</c> by <c>db/init</c> (owned by <c>booking_migrator</c>, which owns its
    /// <c>public</c> schema) but with no migration applied. Returns its <c>booking_migrator</c> connection string.
    /// </summary>
    public async Task<string> CreateUnmigratedDatabaseAsync(string name, CancellationToken cancellationToken)
    {
        var identifier = new NpgsqlCommandBuilder().QuoteIdentifier(name);
        await ExecuteAsSuperuserAsync("postgres", cancellationToken,
            $"DROP DATABASE IF EXISTS {identifier}",
            $"CREATE DATABASE {identifier} OWNER booking_migrator ENCODING 'UTF8' TEMPLATE template0",
            $"REVOKE ALL ON DATABASE {identifier} FROM PUBLIC",
            $"GRANT CONNECT ON DATABASE {identifier} TO booking_app",
            $"ALTER DATABASE {identifier} SET timezone TO 'UTC'");
        await ExecuteAsSuperuserAsync(name, cancellationToken,
            "ALTER SCHEMA public OWNER TO booking_migrator",
            "REVOKE ALL ON SCHEMA public FROM PUBLIC",
            "GRANT USAGE ON SCHEMA public TO booking_app");
        return new NpgsqlConnectionStringBuilder(MigratorConnectionString) { Database = name }.ConnectionString;
    }

    /// <summary>Runs <c>db/scripts/booking.sql</c> as <c>booking_migrator</c>, as the CI <c>db</c> job does with psql.</summary>
    public async Task ApplySqlScriptAsync(CancellationToken cancellationToken)
    {
        var script = await File.ReadAllTextAsync(SqlScriptPath, cancellationToken);
        await using var connection = new NpgsqlConnection(MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Context as the runtime role, as booking-api connects.</summary>
    public BookingDbContext CreateAppContext() => CreateContext(AppConnectionString);

    /// <summary>
    /// Context as the runtime role with the interceptor the API registers (no acting user, as in tools), so a save
    /// appends its events, audit rows and read-model rows (F-54, F-55) as a booking change through the API does.
    /// </summary>
    public BookingDbContext CreateWriterContext() => CreateWriterContext(AppConnectionString);

    /// <inheritdoc cref="CreateWriterContext()"/>
    public static BookingDbContext CreateWriterContext(string connectionString) =>
        new(new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(connectionString).AddInterceptors(new Infrastructure.Auditing.AuditInterceptor(currentUser: null)).Options);

    /// <summary>Context as the DDL owner, as the migrate step connects.</summary>
    public BookingDbContext CreateMigratorContext() => CreateContext(MigratorConnectionString);

    private static BookingDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connectionString).Options);

    private async Task ExecuteAsSuperuserAsync(string database, CancellationToken cancellationToken, params string[] statements)
    {
        var superuser = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;
        await using var connection = new NpgsqlConnection(superuser);
        await connection.OpenAsync(cancellationToken);
        // One statement per command: CREATE DATABASE cannot run inside the implicit transaction of a batch.
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private string ConnectionString(string username, string password) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = "booking",
            Username = username,
            Password = password,
        }.ConnectionString;

    internal static string RepositoryRoot()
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
