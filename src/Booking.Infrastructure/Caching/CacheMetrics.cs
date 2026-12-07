using System.Diagnostics.Metrics;

namespace Booking.Infrastructure.Caching;

/// <summary>ADR 0013 metrics, on the <c>Booking.Cache</c> meter (exported once OpenTelemetry is wired, F-64).</summary>
public sealed class CacheMetrics
{
    public const string MeterName = "Booking.Cache";

    private readonly Counter<long> _requests;
    private readonly Counter<long> _errors;
    private readonly Counter<long> _invalidations;

    public CacheMetrics(IMeterFactory? meterFactory)
    {
        var meter = meterFactory?.Create(MeterName) ?? new Meter(MeterName);
        _requests = meter.CreateCounter<long>("cache_requests_total", description: "Availability searches by cache result: hit, miss or bypass (Redis unavailable).");
        _errors = meter.CreateCounter<long>("cache_errors_total", description: "Failed Redis operations, each treated as a cache miss.");
        _invalidations = meter.CreateCounter<long>("cache_invalidations_total", description: "Invalidations after booking changes, by outcome.");
    }

    public void Request(string result) => _requests.Add(1, new KeyValuePair<string, object?>("result", result));

    public void Error(string operation) => _errors.Add(1, new KeyValuePair<string, object?>("operation", operation));

    public void Invalidation(string outcome) => _invalidations.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}
