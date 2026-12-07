using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Notification.Worker.Infrastructure.Persistence;

/// <summary>Readiness: the migrated schema is readable as <c>notification_app</c>.</summary>
internal sealed class NotificationDatabaseHealthCheck(IServiceScopeFactory scopes) : IHealthCheck
{
    public const string Name = "notification-db";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            await db.ProcessedMessages.AnyAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}
