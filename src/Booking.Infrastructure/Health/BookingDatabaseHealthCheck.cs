using System.Data.Common;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Booking.Infrastructure.Health;

/// <summary>
/// Readiness (F-34): the API can use the migrated schema as <c>booking_app</c>. The probe calls
/// <c>available_rooms</c>, so it needs the <c>Rooms</c> and <c>Bookings</c> tables, the routine of the
/// latest migration and the runtime grants: a database that is up but not (fully) migrated is not ready.
/// Pending migrations are not compared, because <c>booking_app</c> may not read <c>__EFMigrationsHistory</c>
/// (ADR 0018 grant matrix).
/// <para>
/// <c>/health/ready</c> is anonymous, so one probe at a time reaches the database and its result is reused
/// for <see cref="CacheFor"/>: a flood of requests costs at most one pooled connection. The response carries
/// no details; a failure's exception goes to the server log only.
/// </para>
/// Registered as a singleton.
/// </summary>
public sealed class BookingDatabaseHealthCheck(IServiceScopeFactory scopes, TimeProvider time) : IHealthCheck, IDisposable
{
    public const string Name = "postgresql";

    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HealthCheckResult _last;
    private DateTimeOffset _lastAt = DateTimeOffset.MinValue;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (IsFresh())
        {
            return _last;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsFresh())
            {
                _last = await ProbeAsync(context.Registration.FailureStatus, cancellationToken).ConfigureAwait(false);
                _lastAt = time.GetUtcNow();
            }

            return _last;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private bool IsFresh() => time.GetUtcNow() - _lastAt < CacheFor;

    private async Task<HealthCheckResult> ProbeAsync(HealthStatus failureStatus, CancellationToken cancellationToken)
    {
        try
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var database = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
                await database.Database
                    .SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM public.available_rooms({Room.DefaultHotelId}, current_date, current_date + 1)) AS "Value" """)
                    .SingleAsync(cancellationToken)
                    .ConfigureAwait(false);
                return HealthCheckResult.Healthy();
            }
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or TimeoutException)
        {
            return new HealthCheckResult(failureStatus, exception: exception);
        }
    }
}
