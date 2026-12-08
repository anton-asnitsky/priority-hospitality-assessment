using System.Diagnostics.Metrics;
using Booking.Application.Abstractions;
using Booking.Application.Pricing;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Pricing.Generated;
using Booking.Infrastructure.Pricing.Generated.Api.Prices.Quote;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Polly;

namespace Booking.Infrastructure.Pricing;

/// <summary>
/// <c>PricingService:*</c> (ADR 0008, deployment.md 5.1-5.2). Without <see cref="BaseUrl"/> booking-api prices with the
/// static rate (A-02) and never calls pricing-api.
/// </summary>
public sealed class PricingServiceOptions
{
    public const string SectionName = "PricingService";

    /// <summary>pricing-api on the internal network, e.g. <c>http://pricing-api:8080</c>; empty = static pricing.</summary>
    public string? BaseUrl { get; set; }

    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(1);

    public int MaxRetries { get; set; } = 2;

    /// <summary>Base of the exponential backoff (with jitter) between attempts.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    public double BreakFailureRatio { get; set; } = 0.5;

    public int BreakMinimumThroughput { get; set; } = 10;

    public TimeSpan BreakSamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(15);

    public bool Enabled => !string.IsNullOrWhiteSpace(BaseUrl);

    /// <summary>The validated base address: absolute http(s), no credentials, query or fragment.</summary>
    public Uri BaseAddress()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0)
        {
            throw new InvalidOperationException($"{SectionName}:BaseUrl must be an absolute http(s) URL without credentials, query or fragment.");
        }

        return uri;
    }

    internal void Validate()
    {
        _ = BaseAddress();
        if (AttemptTimeout <= TimeSpan.Zero || TotalTimeout <= AttemptTimeout || MaxRetries is < 0 or > 5
            || RetryBaseDelay < TimeSpan.Zero || BreakFailureRatio is <= 0 or > 1 || BreakMinimumThroughput < 2
            || BreakSamplingDuration < 2 * AttemptTimeout || BreakDuration <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName} resilience settings are out of range (ADR 0008).");
        }
    }
}

/// <summary><c>pricing_fallback_total</c> on the <c>Booking.Pricing</c> meter (ADR 0008), by reason.</summary>
public sealed class PricingMetrics
{
    public const string MeterName = "Booking.Pricing";

    private readonly Counter<long> _fallbacks;

    public PricingMetrics(IMeterFactory? meterFactory)
    {
        var meter = meterFactory?.Create(MeterName) ?? new Meter(MeterName);
        _fallbacks = meter.CreateCounter<long>("pricing_fallback_total", description: "Quotes charged at the static rate because pricing-api gave no usable quote.");
    }

    public void Fallback(string reason) => _fallbacks.Add(1, new KeyValuePair<string, object?>("reason", reason));
}

/// <summary>
/// booking-api's own token for pricing-api (F-71, ADR 0014 section 6: <c>aud=pricing-api</c>, scope <c>prices.member</c>),
/// signed with the issuer key. Sent only with a <c>guestId</c>: pricing-api then applies that guest's tier.
/// </summary>
public interface IPricingServiceToken
{
    /// <summary>A valid bearer token (cached until shortly before it expires).</summary>
    string GetToken();
}

/// <summary>A response that parsed but is not a quote for the asked stay (ADR 0008: treated as a failure).</summary>
public sealed class InvalidPriceQuoteException(string message) : Exception(message);

/// <summary>
/// Calls pricing-api through the Kiota client generated from <c>docs/api/pricing-api.yaml</c> (D-15). The
/// <see cref="HttpClient"/> carries the resilience pipeline; no Kiota retry or redirect handler is attached. A quote for
/// a guest carries <c>guestId</c> and the service token; without a token source the guest is left out (public price).
/// </summary>
public sealed class PricingServiceClient(
    HttpClient http, PricingServiceOptions options, ICorrelationContext? correlation = null, IPricingServiceToken? token = null)
{
    /// <summary>Upper bound for one night (sanity check of the response, not a business rule).</summary>
    public const decimal MaxNightlyRate = 10_000m;

    public const string Currency = "USD";

    public async Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, Guid? guestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stay);
        var member = guestId is { } id && id != Guid.Empty && token is not null ? id : (Guid?)null;
        using var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: http)
        {
            BaseUrl = options.BaseAddress().ToString().TrimEnd('/'),
        };
        var response = await new PricingApiClient(adapter).Api.Prices.Quote.GetAsync(
            request =>
            {
                request.QueryParameters.HotelId = hotelId;
                request.QueryParameters.RoomType = Enum.Parse<GetRoomTypeQueryParameterType>(roomType.ToString());
                request.QueryParameters.Checkin = new Date(stay.CheckIn.Year, stay.CheckIn.Month, stay.CheckIn.Day);
                request.QueryParameters.Checkout = new Date(stay.CheckOut.Year, stay.CheckOut.Month, stay.CheckOut.Day);
                if (correlation?.CorrelationId is { Length: > 0 } correlationId)
                {
                    request.Headers.Add("X-Correlation-ID", correlationId);
                }

                if (member is { } guest)
                {
                    request.QueryParameters.GuestId = guest;
                    request.Headers.Add("Authorization", $"Bearer {token!.GetToken()}");
                }
            },
            cancellationToken);
        return Map(response, hotelId, roomType, stay);
    }

    /// <summary>Accepts only a complete quote for exactly the asked hotel, room type and nights, in USD.</summary>
    internal static PriceQuote Map(Generated.Models.PriceQuote? quote, int hotelId, RoomType roomType, StayPeriod stay)
    {
        if (quote is null)
        {
            throw new InvalidPriceQuoteException("empty response");
        }

        if (quote.HotelId != hotelId || quote.RoomType?.ToString() != roomType.ToString()
            || ToDateOnly(quote.CheckIn) != stay.CheckIn || ToDateOnly(quote.CheckOut) != stay.CheckOut)
        {
            throw new InvalidPriceQuoteException("quote for another stay");
        }

        if (quote.Currency != Currency || quote.Source != nameof(PriceSource.PricingService))
        {
            throw new InvalidPriceQuoteException("unexpected currency or source");
        }

        var nights = quote.Nights ?? [];
        if (nights.Count != stay.Nights)
        {
            throw new InvalidPriceQuoteException("wrong number of nights");
        }

        var total = 0m;
        for (var i = 0; i < nights.Count; i++)
        {
            if (ToDateOnly(nights[i].Date) != stay.CheckIn.AddDays(i) || nights[i].Rate is not { } rate
                || !double.IsFinite(rate) || rate < 0 || (decimal)rate > MaxNightlyRate)
            {
                throw new InvalidPriceQuoteException("invalid night");
            }

            total += Cents((decimal)rate);
        }

        if (quote.Total is not { } reported || !double.IsFinite(reported) || Math.Abs((decimal)reported - total) > 0.005m)
        {
            throw new InvalidPriceQuoteException("total is not the sum of the nights");
        }

        return new PriceQuote(Cents(total / nights.Count), Cents(total), Currency, PriceSource.PricingService);
    }

    /// <summary>Rounded to cents with scale 2, so the API prints 450.00 like the static rate (a JSON number has no scale).</summary>
    private static decimal Cents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero) + 0.00m;

    private static DateOnly? ToDateOnly(Date? date) => date is { } d ? new DateOnly(d.Year, d.Month, d.Day) : null;
}

/// <summary>
/// The <see cref="IPricingProvider"/> when pricing-api is configured: its quote, or the static rate flagged
/// <see cref="PriceSource.Fallback"/> on timeout, error status, open circuit or invalid response (D-05: never a 503).
/// </summary>
public sealed partial class FallbackPricingProvider(PricingServiceClient client, PricingMetrics metrics, ILogger<FallbackPricingProvider> logger)
    : IPricingProvider
{
    public async Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, Guid? guestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stay);
        try
        {
            return await client.QuoteAsync(hotelId, roomType, stay, guestId, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            var reason = Reason(ex);
            metrics.Fallback(reason);
            // Only our own fixed texts are logged (no URL, body or upstream message).
            LogFallback(logger, reason, ex is InvalidPriceQuoteException invalid ? invalid.Message : ex.GetType().Name);
            return StaticPricingProvider.Quote(stay, PriceSource.Fallback);
        }
    }

    private static string Reason(Exception ex) => ex switch
    {
        Polly.CircuitBreaker.BrokenCircuitException => "circuit_open",
        Polly.Timeout.TimeoutRejectedException or TaskCanceledException => "timeout",
        ApiException => "error_status",
        InvalidPriceQuoteException => "invalid_quote",
        HttpRequestException => "unreachable",
        _ => "error",
    };

    [LoggerMessage(EventId = 5231, Level = LogLevel.Warning, Message = "pricing-api gave no usable quote ({Reason}, {Error}); charging the static rate")]
    private static partial void LogFallback(ILogger logger, string reason, string error);
}

internal static partial class CircuitLog
{
    [LoggerMessage(EventId = 5232, Level = LogLevel.Warning, Message = "pricing-api circuit opened for {BreakDuration}: quotes fall back to the static rate")]
    public static partial void Opened(ILogger logger, TimeSpan breakDuration);

    [LoggerMessage(EventId = 5233, Level = LogLevel.Information, Message = "pricing-api circuit closed: quotes come from pricing-api again")]
    public static partial void Closed(ILogger logger);
}

public static class PricingSetup
{
    /// <summary>Static pricing (A-02) unless <c>PricingService:BaseUrl</c> is set; then pricing-api with fallback.</summary>
    /// <summary>Circuit transitions are logged here because Polly's own logs are off (they repeat every attempt).</summary>
    public static IServiceCollection AddPricing(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.GetSection(PricingServiceOptions.SectionName).Get<PricingServiceOptions>() ?? new PricingServiceOptions();
        if (!options.Enabled)
        {
            services.AddSingleton<IPricingProvider, StaticPricingProvider>();
            return services;
        }

        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton(provider => new PricingMetrics(provider.GetService<IMeterFactory>()));
        services.AddHttpClient<PricingServiceClient>(http => http.Timeout = Timeout.InfiniteTimeSpan)
            // A quote never follows a redirect off the internal network.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
            .AddStandardResilienceHandler()
            .Configure((resilience, provider) =>
            {
                var log = provider.GetRequiredService<ILoggerFactory>().CreateLogger<FallbackPricingProvider>();
                resilience.AttemptTimeout.Timeout = options.AttemptTimeout;
                resilience.TotalRequestTimeout.Timeout = options.TotalTimeout;
                resilience.Retry.MaxRetryAttempts = options.MaxRetries;
                resilience.Retry.BackoffType = DelayBackoffType.Exponential;
                resilience.Retry.UseJitter = true;
                resilience.Retry.Delay = options.RetryBaseDelay;
                resilience.CircuitBreaker.FailureRatio = options.BreakFailureRatio;
                resilience.CircuitBreaker.MinimumThroughput = options.BreakMinimumThroughput;
                resilience.CircuitBreaker.SamplingDuration = options.BreakSamplingDuration;
                resilience.CircuitBreaker.BreakDuration = options.BreakDuration;
                resilience.CircuitBreaker.OnOpened = args =>
                {
                    CircuitLog.Opened(log, args.BreakDuration);
                    return ValueTask.CompletedTask;
                };
                resilience.CircuitBreaker.OnClosed = _ =>
                {
                    CircuitLog.Closed(log);
                    return ValueTask.CompletedTask;
                };
            });
        services.AddTransient<IPricingProvider, FallbackPricingProvider>();
        return services;
    }
}
