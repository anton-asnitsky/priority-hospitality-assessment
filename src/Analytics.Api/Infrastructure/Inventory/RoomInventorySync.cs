using Analytics.Api.Application;
using Analytics.Api.Domain;
using Analytics.Api.Infrastructure.Inventory.Generated;
using BuildingBlocks.ServiceClients;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;

namespace Analytics.Api.Infrastructure.Inventory;

/// <summary><c>BookingApi:*</c>: booking-api's internal address and analytics-api's service client (ADR 0014 section 6).</summary>
public sealed class BookingApiOptions : ServiceClientOptions
{
    public const string SectionName = "BookingApi";

    /// <summary>The published demo secret (residual RR-19, as for pricing), refused outside Development unless allowed.</summary>
    public const string DemoClientSecret = "dev-only-analytics-client";

    /// <summary>Scope of this service's token.</summary>
    public const string Scope = "rooms.read";

    public BookingApiOptions() => ClientId = "analytics";

    /// <summary>How often the inventory is reloaded after the first success (rooms are seed data today).</summary>
    public TimeSpan InventoryRefresh { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Wait before the next try after a failed load.</summary>
    public TimeSpan InventoryRetry { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// <see cref="IRoomInventorySource"/> through the Kiota client generated from <c>docs/api/booking-internal.yaml</c>
/// (D-15). No Kiota retry or redirect handler: a token never follows a redirect, and <see cref="RoomInventorySync"/>
/// retries on its own schedule.
/// </summary>
internal sealed class BookingRoomsClient(HttpClient http, ServiceTokenProvider tokens, IOptions<BookingApiOptions> options) : IRoomInventorySource
{
    public async Task<IReadOnlyList<InventoryRoom>> ListAsync(CancellationToken cancellationToken)
    {
        using var adapter = new HttpClientRequestAdapter(new BaseBearerTokenAuthenticationProvider(tokens), httpClient: http)
        {
            BaseUrl = options.Value.BaseUrl.ToString().TrimEnd('/'),
        };
        try
        {
            var inventory = await new BookingInternalClient(adapter).Internal.Rooms.GetAsync(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("booking-api returned no room inventory.");
            return (inventory.Rooms ?? []).Select(Map).ToList();
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 401)
        {
            tokens.Invalidate();
            throw;
        }
    }

    private static InventoryRoom Map(Generated.Models.RoomInventoryItem item) =>
        item is { RoomId: > 0 and var roomId, HotelId: > 0 and var hotelId, RoomType: { } type, Status: { } status }
            ? new InventoryRoom(roomId, hotelId, type.ToString(), status.ToString())
            : throw new InvalidOperationException("booking-api returned an incomplete room.");
}

/// <summary>Whether the inventory has been loaded at least once (readiness reports Degraded until then).</summary>
internal sealed class InventoryStatus
{
    private long _loadedAtTicks;

    public DateTimeOffset? LoadedAt => Interlocked.Read(ref _loadedAtTicks) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    public string? LastError { get; set; }

    public void Loaded(DateTimeOffset at)
    {
        Interlocked.Exchange(ref _loadedAtTicks, at.UtcTicks);
        LastError = null;
    }
}

/// <summary>
/// Bootstraps the room inventory from booking-api at start and reloads it periodically (events README:
/// <c>RoomInventoryChanged</c> keeps it current once booking publishes it; rooms are seed data today). Until the first
/// load occupancy reports 0 sellable rooms (0 %), and readiness says so.
/// </summary>
internal sealed partial class RoomInventorySync(
    IServiceScopeFactory scopes, InventoryStatus status, IOptions<BookingApiOptions> options, TimeProvider time, ILogger<RoomInventorySync> logger)
    : BackgroundService
{
    public async Task SyncOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var rooms = await scope.ServiceProvider.GetRequiredService<IRoomInventorySource>().ListAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IInventoryStore>().ReplaceAsync(rooms, cancellationToken);
        status.Loaded(time.GetUtcNow());
        LogLoaded(logger, rooms.Count);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.Value.InventoryRefresh;
            try
            {
                await SyncOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                status.LastError = ex.GetType().Name;
                LogFailed(logger, ex.GetType().Name);
                delay = options.Value.InventoryRetry;
            }

            await Task.Delay(delay, time, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 6801, Level = LogLevel.Information, Message = "Room inventory loaded from booking-api ({Count} rooms)")]
    private static partial void LogLoaded(ILogger logger, int count);

    [LoggerMessage(EventId = 6802, Level = LogLevel.Warning, Message = "Room inventory load failed ({Error}); retrying")]
    private static partial void LogFailed(ILogger logger, string error);
}

/// <summary>Readiness: Degraded until the inventory is loaded (occupancy shows 0 sellable rooms), never Unhealthy (P5).</summary>
internal sealed class InventoryHealthCheck(InventoryStatus status) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public const string Name = "room-inventory";

    public Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.LoadedAt is { } at
            ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy($"Loaded at {at:O}.")
            : new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult(
                context.Registration.FailureStatus, $"Not loaded ({status.LastError ?? "starting"})."));
}
