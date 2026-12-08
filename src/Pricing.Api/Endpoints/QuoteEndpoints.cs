using System.Diagnostics;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Pricing.Api.Application;
using Pricing.Api.Domain;
using Pricing.Api.Infrastructure.Auth;

namespace Pricing.Api.Endpoints;

/// <summary><c>PricingQuote</c> in <c>docs/api/pricing-api.yaml</c>.</summary>
public sealed record QuoteResponse(
    int HotelId,
    string RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    string Currency,
    IReadOnlyList<NightResponse> Nights,
    decimal Total,
    string Source)
{
    /// <summary>ADR 0008 <c>PriceSource</c>: this service; booking-api records <c>Fallback</c> when it cannot reach it.</summary>
    public const string PricingService = "PricingService";

    public static QuoteResponse From(Quote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        return new(quote.HotelId, quote.RoomType, quote.CheckIn, quote.CheckOut, quote.Currency,
            quote.Nights.Select(n => new NightResponse(n.Date, n.Rate, n.AppliedRules)).ToList(), quote.Total, PricingService);
    }
}

public sealed record NightResponse(DateOnly Date, decimal Rate, IReadOnlyList<string> AppliedRules);

/// <summary><c>RateLimiting:Quote:*</c>: pricing-api's own limit per caller address, behind the gateway's 60/min per client.</summary>
public sealed class QuoteRateLimitOptions
{
    public const string SectionName = "RateLimiting:Quote";

    /// <summary>
    /// Per caller address and window. Callers are the gateway (all browsers share its address) and booking-api, so this
    /// is a safety net well above the edge's per-client limit (ADR 0016 <c>pricing-quote</c>).
    /// </summary>
    public int PermitLimit { get; set; } = 1200;

    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// <c>GET /api/prices/quote</c> (F-53, services.md 6.2): anonymous, public data. Parameters are parsed here so a
/// malformed value is a 400 <c>validation_failed</c> with <c>invalid_format</c>, as in booking-api. <c>guestId</c>
/// (F-71) counts only for booking-api's token (<see cref="PricingAuth.MayPriceFor"/>); otherwise it is ignored and the
/// quote is the public price, the same answer as without it.
/// </summary>
public static class QuoteEndpoints
{
    public const string RateLimitPolicy = "pricing-quote";

    public static IServiceCollection AddQuoteRateLimit(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<QuoteRateLimitOptions>()
            .Bind(configuration.GetSection(QuoteRateLimitOptions.SectionName))
            .Validate(o => o.PermitLimit >= 1 && o.WindowSeconds is >= 1 and <= 3600, "RateLimiting:Quote values must be positive.")
            .ValidateOnStart();
        return services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(RateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<QuoteRateLimitOptions>>().Value;
                // Keyed on the TCP peer (the gateway or booking-api). X-Forwarded-For is ignored on purpose: there is
                // no forwarded-headers middleware, so a caller cannot pick its own partition (threat model T-22).
                return RateLimitPartition.GetSlidingWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new SlidingWindowRateLimiterOptions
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

    public static IEndpointRouteBuilder MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/prices/quote", GetQuoteAsync)
            .WithName("getPriceQuote")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    internal static async Task<Results<Ok<QuoteResponse>, ProblemHttpResult>> GetQuoteAsync(
        string? hotelId, string? roomType, string? checkin, string? checkout, string? guestId, GetQuote getQuote,
        IOptions<JwtValidationOptions> jwt, HttpContext http, CancellationToken cancellationToken)
    {
        var formatErrors = new Dictionary<string, (string Message, string Code)>(StringComparer.Ordinal);
        var parsedHotel = Parse(hotelId, "hotelId", "Hotel id must be a whole number.", formatErrors,
            static v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (int?)null);
        var parsedCheckIn = Parse(checkin, "checkin", "Check-in must be a date (yyyy-MM-dd).", formatErrors, ParseDate);
        var parsedCheckOut = Parse(checkout, "checkout", "Check-out must be a date (yyyy-MM-dd).", formatErrors, ParseDate);
        var parsedGuest = Parse(guestId, "guestId", "Guest id must be a UUID.", formatErrors,
            static v => Guid.TryParseExact(v, "D", out var id) && id != Guid.Empty ? id : (Guid?)null);
        if (roomType is { Length: > 16 })
        {
            formatErrors["roomType"] = ("Room type must be Standard, Deluxe or Suite.", "invalid_value");
        }

        http.Response.Headers.CacheControl = "no-store";
        try
        {
            if (formatErrors.Count > 0)
            {
                throw new QuoteValidationException(formatErrors);
            }

            var member = parsedGuest is { } id && PricingAuth.MayPriceFor(http.User, id, jwt.Value) ? id : (Guid?)null;
            var quote = await getQuote.HandleAsync(new QuoteRequest(parsedHotel, roomType, parsedCheckIn, parsedCheckOut, member), cancellationToken);
            return TypedResults.Ok(QuoteResponse.From(quote));
        }
        catch (QuoteValidationException ex)
        {
            return Problem(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", "validation_failed", http, ex.Errors);
        }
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
            type: status == StatusCodes.Status429TooManyRequests
                ? "https://tools.ietf.org/html/rfc6585#section-4"
                : "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            extensions: extensions);
    }

    private static T? Parse<T>(string? value, string name, string message, Dictionary<string, (string, string)> errors, Func<string, T?> parse)
        where T : struct
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var parsed = value.Length <= 36 ? parse(value) : null;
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

/// <summary>
/// <c>X-Correlation-ID</c> (F-42), as in booking-api: echoed when valid (1..64 of <c>[A-Za-z0-9-]</c>), otherwise the
/// trace id; pushed to the Serilog log context as <c>correlation.id</c>.
/// </summary>
internal sealed partial class CorrelationMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-ID";

    // \z, not $: $ also matches before a trailing newline.
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex ValidId();

    public async Task InvokeAsync(HttpContext context)
    {
        // Only a single header value counts; a list is replaced.
        var incoming = context.Request.Headers[Header];
        var id = incoming.Count == 1 && incoming[0] is { } value && ValidId().IsMatch(value)
            ? value
            : Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        context.Response.Headers[Header] = id;
        using (Serilog.Context.LogContext.PushProperty("correlation.id", id))
        {
            await next(context);
        }
    }
}
