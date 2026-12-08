using System.Diagnostics;
using System.Threading.RateLimiting;
using Loyalty.Api.Application;
using Loyalty.Api.Domain;
using Loyalty.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Loyalty.Api.Endpoints;

/// <summary><c>Tier</c> in <c>docs/api/loyalty-api.yaml</c>.</summary>
public sealed record TierResponse(string Tier, int MinPoints, decimal DiscountPercent, bool LateCheckout)
{
    public static TierResponse? From(TierRule? rule) => rule is null ? null : new(rule.Tier, rule.MinPoints, rule.DiscountPercent, rule.LateCheckout);
}

/// <summary><c>LoyaltyMember</c>.</summary>
public sealed record MemberResponse(
    Guid GuestId,
    TierResponse? Tier,
    int PointsBalance,
    int PendingPoints,
    TierResponse? NextTier,
    int? PointsToNextTier,
    DateTimeOffset? UpdatedAt)
{
    public static MemberResponse From(MemberView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new(view.GuestId, TierResponse.From(view.Tier), view.PointsBalance, view.PendingPoints, TierResponse.From(view.NextTier),
            view.PointsToNextTier, view.UpdatedAt);
    }
}

/// <summary><c>LedgerEntry</c>.</summary>
public sealed record LedgerEntryResponse(
    long Id,
    string Kind,
    int Points,
    Guid? BookingId,
    DateOnly? StayCheckOut,
    bool Pending,
    string? ReasonCode,
    string? ActorRole,
    DateTimeOffset OccurredAt)
{
    public static LedgerEntryResponse From(LedgerItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(item.Id, item.Kind, item.Points, item.BookingId, item.StayCheckOut, item.Pending, item.ReasonCode, item.ActorRole, item.OccurredAt);
    }
}

/// <summary><c>LedgerPage</c>.</summary>
public sealed record LedgerPageResponse(IReadOnlyList<LedgerEntryResponse> Items, int Page, int PageSize, int Total);

/// <summary><c>LoyaltyExport</c>: schema version 1, the member and the whole ledger.</summary>
public sealed record ExportResponse(string SchemaVersion, DateTimeOffset ExportedAt, MemberResponse Member, IReadOnlyList<LedgerEntryResponse> Ledger);

/// <summary><c>PointsAdjustment</c>: a signed number of points and a reason code.</summary>
public sealed record AdjustmentRequest(int? Points, string? Reason);

/// <summary><c>RateLimiting:Loyalty:*</c> and <c>RateLimiting:LoyaltyExport:*</c>, per signed-in user.</summary>
public sealed class LoyaltyRateLimitOptions
{
    public const string SectionName = "RateLimiting:Loyalty";
    public const string ExportSectionName = "RateLimiting:LoyaltyExport";

    public int PermitLimit { get; set; } = 60;

    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// F-71 (services.md 6.5): <c>/api/loyalty/tiers</c>, <c>/members/{guestId}</c>, <c>/members/{guestId}/ledger</c>,
/// <c>/members/{guestId}/export</c> and Admin's <c>/members/{guestId}/adjustments</c>. Any signed-in user; who may see
/// which member is decided by <see cref="LoyaltyAccess"/> (another guest's member is 403, D-04). Parameters are parsed
/// here so a malformed value is a 400 <c>validation_failed</c> as in the other services. Balances are personal data:
/// every response is <c>Cache-Control: no-store</c>.
/// </summary>
public static partial class LoyaltyEndpoints
{
    public const string RateLimitPolicy = "loyalty";
    public const string ExportRateLimitPolicy = "loyalty-export";
    public const int MaxPageSize = 100;

    public static IServiceCollection AddLoyaltyRateLimit(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LoyaltyRateLimitOptions>(RateLimitPolicy)
            .Bind(configuration.GetSection(LoyaltyRateLimitOptions.SectionName))
            .Validate(o => o.PermitLimit >= 1 && o.WindowSeconds is >= 1 and <= 3600, "RateLimiting:Loyalty values must be positive.")
            .ValidateOnStart();
        // ADR 0015: an export is the whole of a member's data, so 3 per hour per user, as booking-api's guest export.
        services.AddOptions<LoyaltyRateLimitOptions>(ExportRateLimitPolicy)
            .Configure(o => (o.PermitLimit, o.WindowSeconds) = (3, 3600))
            .Bind(configuration.GetSection(LoyaltyRateLimitOptions.ExportSectionName))
            .Validate(o => o.PermitLimit >= 1 && o.WindowSeconds is >= 1 and <= 86400, "RateLimiting:LoyaltyExport values must be positive.")
            .ValidateOnStart();
        return services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(RateLimitPolicy, context => Partition(context, RateLimitPolicy));
            limiter.AddPolicy(ExportRateLimitPolicy, context => Partition(context, ExportRateLimitPolicy));
            limiter.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "10";
                await Problem(StatusCodes.Status429TooManyRequests, "Too many requests.", "rate_limited", context.HttpContext)
                    .ExecuteAsync(context.HttpContext);
            };
        });
    }

    public static IEndpointRouteBuilder MapLoyaltyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/loyalty").RequireAuthorization();
        group.MapGet("/tiers", GetTiersAsync).WithName("getLoyaltyTiers").RequireRateLimiting(RateLimitPolicy);
        group.MapGet("/members/{guestId}", GetMemberAsync).WithName("getLoyaltyMember").RequireRateLimiting(RateLimitPolicy);
        group.MapGet("/members/{guestId}/ledger", GetLedgerAsync).WithName("getLoyaltyLedger").RequireRateLimiting(RateLimitPolicy);
        group.MapGet("/members/{guestId}/export", ExportAsync).WithName("exportLoyaltyMember").RequireRateLimiting(ExportRateLimitPolicy);
        group.MapPost("/members/{guestId}/adjustments", AdjustAsync).WithName("adjustLoyaltyPoints").RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    internal static async Task<IResult> GetTiersAsync(MemberQueries queries, CancellationToken cancellationToken)
    {
        var rules = await queries.TiersAsync(cancellationToken);
        return TypedResults.Ok(rules.Select(r => TierResponse.From(r)!).ToList());
    }

    internal static Task<IResult> GetMemberAsync(string guestId, MemberQueries queries, HttpContext http, CancellationToken cancellationToken) =>
        RunAsync(guestId, http, null, async (caller, id) => TypedResults.Ok(MemberResponse.From(await queries.MemberAsync(caller, id, cancellationToken))));

    internal static Task<IResult> GetLedgerAsync(
        string guestId, string? page, string? pageSize, MemberQueries queries, HttpContext http, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, (string Message, string Code)>(StringComparer.Ordinal);
        var pageNumber = PositiveInt(page, "page", 1, 10_000, errors);
        var size = PositiveInt(pageSize, "pageSize", 20, MaxPageSize, errors);
        return RunAsync(guestId, http, errors, async (caller, id) =>
        {
            var result = await queries.LedgerAsync(caller, id, pageNumber, size, cancellationToken);
            return TypedResults.Ok(new LedgerPageResponse([.. result.Items.Select(LedgerEntryResponse.From)], result.Page, result.PageSize, result.Total));
        });
    }

    internal static Task<IResult> ExportAsync(
        string guestId, MemberQueries queries, HttpContext http, ILoggerFactory loggers, CancellationToken cancellationToken) =>
        RunAsync(guestId, http, null, async (caller, id) =>
        {
            var logger = loggers.CreateLogger(typeof(LoyaltyEndpoints));
            var actor = Subject(http);
            try
            {
                var export = await queries.ExportAsync(caller, id, cancellationToken);
                LogExport(logger, actor, caller.Role, id, allowed: true);
                http.Response.Headers.ContentDisposition = $"attachment; filename=\"loyalty-export-{export.ExportedAt.UtcDateTime:yyyy-MM-dd}.json\"";
                return TypedResults.Ok(new ExportResponse("1", export.ExportedAt, MemberResponse.From(export.Member),
                    [.. export.Ledger.Select(LedgerEntryResponse.From)]));
            }
            catch (Exception ex) when (ex is LoyaltyForbiddenException or MemberNotFoundException)
            {
                LogExport(logger, actor, caller.Role, id, allowed: false);
                throw;
            }
        });

    internal static Task<IResult> AdjustAsync(
        string guestId, AdjustmentRequest? request, AdjustPoints adjust, MemberQueries queries, HttpContext http, ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, (string Message, string Code)>(StringComparer.Ordinal);
        if (request?.Points is not { } points)
        {
            errors["points"] = ("Points are required.", "required");
        }
        else if (points == 0 || Math.Abs((long)points) > AdjustPoints.MaxPoints)
        {
            errors["points"] = ($"Points must be non-zero and at most {AdjustPoints.MaxPoints} either way.", "invalid_value");
        }

        if (request?.Reason is null)
        {
            errors["reason"] = ("A reason code is required.", "required");
        }
        else if (!AdjustmentReasons.All.Contains(request.Reason))
        {
            errors["reason"] = ("Reason must be Goodwill or Correction.", "invalid_value");
        }

        return RunAsync(guestId, http, errors, async (caller, id) =>
        {
            var view = await adjust.HandleAsync(caller, id, request!.Points!.Value, request.Reason!, queries, cancellationToken);
            // A security event: who changed whose balance, by how much and why (codes and ids only).
            LogAdjusted(loggers.CreateLogger(typeof(LoyaltyEndpoints)), Subject(http), caller.Role, id, request.Points.Value, request.Reason!);
            return TypedResults.Ok(MemberResponse.From(view));
        });
    }

    private static async Task<IResult> RunAsync(
        string guestId, HttpContext http, Dictionary<string, (string Message, string Code)>? errors, Func<LoyaltyCaller, Guid, Task<IResult>> action)
    {
        http.Response.Headers.CacheControl = "no-store";
        errors ??= new Dictionary<string, (string Message, string Code)>(StringComparer.Ordinal);
        Guid id = default;
        if (guestId.Length > 36 || !Guid.TryParseExact(guestId, "D", out id) || id == Guid.Empty)
        {
            errors["guestId"] = ("Guest id must be a UUID.", "invalid_format");
        }

        if (errors.Count > 0)
        {
            return Problem(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", "validation_failed", http, errors);
        }

        try
        {
            return await action(LoyaltyAuth.CallerOf(http.User), id);
        }
        catch (LoyaltyForbiddenException)
        {
            return Problem(StatusCodes.Status403Forbidden, "Forbidden", "forbidden", http);
        }
        catch (MemberNotFoundException)
        {
            return Problem(StatusCodes.Status404NotFound, "Not Found", "member_erased", http);
        }
        catch (InsufficientPointsException)
        {
            return Problem(StatusCodes.Status409Conflict, "The balance does not cover this debit.", "insufficient_points", http);
        }
        catch (ConcurrentUpdateException)
        {
            return Problem(StatusCodes.Status409Conflict, "The member changed at the same time; try again.", "concurrency_conflict", http);
        }
    }

    private static int PositiveInt(string? value, string name, int fallback, int max, Dictionary<string, (string, string)> errors)
    {
        if (value is null)
        {
            return fallback;
        }

        if (value.Length > 6 || !int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            || parsed < 1 || parsed > max)
        {
            errors[name] = ($"Must be a whole number from 1 to {max}.", "invalid_value");
            return fallback;
        }

        return parsed;
    }

    private static RateLimitPartition<string> Partition(HttpContext context, string policy)
    {
        var limits = context.RequestServices.GetRequiredService<IOptionsMonitor<LoyaltyRateLimitOptions>>().Get(policy);
        // Runs after authorization, so the partition is the validated subject, never a client-chosen value.
        var subject = context.User.FindFirst("sub")?.Value ?? "anonymous";
        return RateLimitPartition.GetSlidingWindowLimiter(subject, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limits.PermitLimit,
            Window = TimeSpan.FromSeconds(limits.WindowSeconds),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
        });
    }

    private static string Subject(HttpContext http) => http.User.FindFirst("sub")?.Value ?? "unknown";

    internal static ProblemHttpResult Problem(
        int status, string title, string code, HttpContext http, IReadOnlyDictionary<string, (string Message, string Code)>? errors = null)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["traceId"] = Activity.Current?.Id ?? http.TraceIdentifier,
        };
        if (errors is not null)
        {
            extensions["errors"] = errors.ToDictionary(e => e.Key, e => new[] { e.Value.Message }, StringComparer.Ordinal);
            extensions["errorCodes"] = errors.ToDictionary(e => e.Key, e => new[] { e.Value.Code }, StringComparer.Ordinal);
        }

        return TypedResults.Problem(
            statusCode: status,
            title: title,
            type: status switch
            {
                StatusCodes.Status429TooManyRequests => "https://tools.ietf.org/html/rfc6585#section-4",
                StatusCodes.Status403Forbidden => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
                StatusCodes.Status404NotFound => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
                StatusCodes.Status409Conflict => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                _ => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            },
            extensions: extensions);
    }

    [LoggerMessage(EventId = 7107, Level = LogLevel.Information, Message = "Security: loyalty export of guest {GuestId} by user {ActorId} ({ActorRole}), allowed {Allowed}")]
    private static partial void LogExport(ILogger logger, string actorId, string actorRole, Guid guestId, bool allowed);

    [LoggerMessage(EventId = 7108, Level = LogLevel.Warning, Message = "Security: loyalty points of guest {GuestId} adjusted by {Points} ({Reason}) by user {ActorId} ({ActorRole})")]
    private static partial void LogAdjusted(ILogger logger, string actorId, string actorRole, Guid guestId, int points, string reason);
}
