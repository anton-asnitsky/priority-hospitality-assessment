using System.Diagnostics;
using System.Globalization;
using System.Threading.RateLimiting;
using Analytics.Api.Application;
using Analytics.Api.Domain;
using Analytics.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Analytics.Api.Endpoints;

/// <summary><c>OccupancyReport</c> in <c>docs/api/analytics-api.yaml</c>.</summary>
public sealed record OccupancyResponse(int HotelId, DateOnly From, DateOnly To, decimal AveragePercent, IReadOnlyList<OccupancyDayResponse> Days)
{
    public static OccupancyResponse Create(int hotelId, DayRange range, IReadOnlyList<OccupancyDay> days)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(days);
        var sold = days.Sum(d => d.RoomsSold);
        var available = days.Sum(d => d.RoomsAvailable);
        var average = available == 0 ? 0m : Math.Round(100m * sold / available, 1, MidpointRounding.AwayFromZero);
        return new(hotelId, range.From, range.To, average, [.. days.Select(d => new OccupancyDayResponse(d.Date, d.RoomsSold, d.RoomsAvailable, d.Percent))]);
    }
}

public sealed record OccupancyDayResponse(DateOnly Date, int RoomsSold, int RoomsAvailable, decimal Percent);

/// <summary><c>BookingTrend</c>.</summary>
public sealed record TrendResponse(int HotelId, DateOnly From, DateOnly To, string Interval, int TotalCreated, int TotalCancelled, IReadOnlyList<TrendDayResponse> Days);

public sealed record TrendDayResponse(DateOnly Date, int Created, int Cancelled);

/// <summary><c>RevenueReport</c>.</summary>
public sealed record RevenueResponse(int HotelId, DateOnly From, DateOnly To, string GroupBy, IReadOnlyList<RevenueLineResponse> Lines);

public sealed record RevenueLineResponse(string RoomType, string Currency, int Nights, decimal Revenue);

/// <summary><c>RateLimiting:Analytics:*</c>: per signed-in user, behind the gateway's global limit.</summary>
public sealed class AnalyticsRateLimitOptions
{
    public const string SectionName = "RateLimiting:Analytics";

    /// <summary>A dashboard load is three requests; 60 per minute leaves room for twenty changes of the range.</summary>
    public int PermitLimit { get; set; } = 60;

    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// F-68 (services.md 6.4): <c>GET /api/analytics/occupancy</c>, <c>/bookings/trend</c>, <c>/revenue</c>. Staff or Admin
/// only (ADR 0014); Staff are limited to their hotel by <see cref="AnalyticsAccess"/>. Parameters are parsed here so a
/// malformed value is a 400 <c>validation_failed</c> with <c>invalid_format</c>, as in booking-api and pricing-api.
/// Business figures: every response is <c>Cache-Control: no-store</c>, so neither a shared cache nor the PWA keeps them.
/// </summary>
public static class ReportEndpoints
{
    public const string RateLimitPolicy = "analytics";

    public static IServiceCollection AddAnalyticsRateLimit(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AnalyticsRateLimitOptions>()
            .Bind(configuration.GetSection(AnalyticsRateLimitOptions.SectionName))
            .Validate(o => o.PermitLimit >= 1 && o.WindowSeconds is >= 1 and <= 3600, "RateLimiting:Analytics values must be positive.")
            .ValidateOnStart();
        return services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(RateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<AnalyticsRateLimitOptions>>().Value;
                // Runs after authorization, so the partition is the validated subject, never a client-chosen value.
                var subject = context.User.FindFirst("sub")?.Value ?? "anonymous";
                return RateLimitPartition.GetSlidingWindowLimiter(subject, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                });
            });
            limiter.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "10";
                await Problem(StatusCodes.Status429TooManyRequests, "Too many requests.", "rate_limited", context.HttpContext)
                    .ExecuteAsync(context.HttpContext);
            };
        });
    }

    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/analytics")
            .RequireAuthorization(AnalyticsAuth.StaffOrAdmin)
            .RequireRateLimiting(RateLimitPolicy);
        group.MapGet("/occupancy", GetOccupancyAsync).WithName("getOccupancy");
        group.MapGet("/bookings/trend", GetTrendAsync).WithName("getBookingTrend");
        group.MapGet("/revenue", GetRevenueAsync).WithName("getRevenue");
        return app;
    }

    internal static Task<IResult> GetOccupancyAsync(
        string? hotelId, string? from, string? to, GetReports reports, HttpContext http, CancellationToken cancellationToken) =>
        RunAsync(hotelId, from, to, extra: null, http, async (caller, hotel, range) =>
            OccupancyResponse.Create(hotel, range, await reports.OccupancyAsync(caller, hotel, range, cancellationToken)));

    internal static Task<IResult> GetTrendAsync(
        string? hotelId, string? from, string? to, string? interval, GetReports reports, HttpContext http, CancellationToken cancellationToken) =>
        RunAsync(hotelId, from, to, Only("interval", interval, "day", "Interval must be day."), http, async (caller, hotel, range) =>
        {
            var days = await reports.TrendAsync(caller, hotel, range, cancellationToken);
            return new TrendResponse(hotel, range.From, range.To, "day", days.Sum(d => d.Created), days.Sum(d => d.Cancelled),
                [.. days.Select(d => new TrendDayResponse(d.Date, d.Created, d.Cancelled))]);
        });

    internal static Task<IResult> GetRevenueAsync(
        string? hotelId, string? from, string? to, string? groupBy, GetReports reports, HttpContext http, CancellationToken cancellationToken) =>
        RunAsync(hotelId, from, to, Only("groupBy", groupBy, "roomType", "Group by must be roomType."), http, async (caller, hotel, range) =>
        {
            var lines = await reports.RevenueAsync(caller, hotel, range, cancellationToken);
            return new RevenueResponse(hotel, range.From, range.To, "roomType",
                [.. lines.Select(l => new RevenueLineResponse(l.RoomType, l.Currency, l.Nights, l.Revenue))]);
        });

    private static (string Name, string Message)? Only(string name, string? value, string allowed, string message) =>
        value is null || value == allowed ? null : (name, message);

    private static async Task<IResult> RunAsync<T>(
        string? hotelId, string? from, string? to, (string Name, string Message)? extra, HttpContext http,
        Func<AnalyticsCaller, int, DayRange, Task<T>> report)
    {
        http.Response.Headers.CacheControl = "no-store";
        var errors = new Dictionary<string, (string Message, string Code)>(StringComparer.Ordinal);
        var caller = AnalyticsAuth.CallerOf(http.User);
        var hotel = hotelId is null
            ? AnalyticsAccess.DefaultHotelFor(caller)
            : Parse(hotelId, "hotelId", "Hotel id must be a whole number.", errors,
                static v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (int?)null) ?? 0;
        var start = Required(from, "from", errors);
        var end = Required(to, "to", errors);
        if (extra is { } invalid)
        {
            errors[invalid.Name] = (invalid.Message, "invalid_value");
        }

        try
        {
            if (errors.Count > 0)
            {
                throw new ReportValidationException(errors);
            }

            var result = await report(caller, hotel, new DayRange(start!.Value, end!.Value));
            return TypedResults.Ok(result);
        }
        catch (ReportValidationException ex)
        {
            return Problem(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", "validation_failed", http, ex.Errors);
        }
        catch (ReportForbiddenException)
        {
            return Problem(StatusCodes.Status403Forbidden, "Forbidden", "forbidden", http);
        }
    }

    private static DateOnly? Required(string? value, string name, Dictionary<string, (string, string)> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            errors[name] = ("This parameter is required (yyyy-MM-dd).", "required");
            return null;
        }

        return Parse(value, name, "Must be a date (yyyy-MM-dd).", errors, ParseDate);
    }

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
                _ => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            },
            extensions: extensions);
    }

    private static T? Parse<T>(string value, string name, string message, Dictionary<string, (string, string)> errors, Func<string, T?> parse)
        where T : struct
    {
        var parsed = value.Length <= 32 ? parse(value) : null;
        if (parsed is null)
        {
            errors[name] = (message, "invalid_format");
        }

        return parsed;
    }

    private static DateOnly? ParseDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date.Year is >= 2000 and <= 2100
            ? date
            : null;
}
