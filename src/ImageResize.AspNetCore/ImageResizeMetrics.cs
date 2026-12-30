using System.Diagnostics.Metrics;

namespace ImageResize.AspNetCore;

/// <summary>
/// OpenTelemetry-compatible metrics emitted by <see cref="Middleware.ImageResizeMiddleware"/>.
/// Subscribe via the meter name <c>ImageResize</c>.
/// </summary>
public sealed class ImageResizeMetrics : IDisposable
{
    /// <summary>Canonical OpenTelemetry meter name (<c>ImageResize</c>).</summary>
    public const string MeterName = "ImageResize";

    private readonly Meter _meter = new(MeterName, "4.0.0");
    private readonly Counter<long> _cacheHits;
    private readonly Counter<long> _cacheMisses;
    private readonly Counter<long> _originalsServed;
    private readonly Counter<long> _errors;
    private readonly Histogram<double> _durationMs;
    private readonly Histogram<long> _bytesServed;

    /// <summary>Initializes the ImageResize metrics instruments.</summary>
    public ImageResizeMetrics()
    {
        _cacheHits = _meter.CreateCounter<long>("imageresize.cache.hits", description: "Cached resized derivatives served.");
        _cacheMisses = _meter.CreateCounter<long>("imageresize.cache.misses", description: "On-demand image resizes performed.");
        _originalsServed = _meter.CreateCounter<long>("imageresize.originals.served", description: "Unmodified original images served.");
        _errors = _meter.CreateCounter<long>("imageresize.errors", description: "Image resize requests that failed.");
        _durationMs = _meter.CreateHistogram<double>("imageresize.duration_ms", unit: "ms", description: "End-to-end middleware processing time.");
        _bytesServed = _meter.CreateHistogram<long>("imageresize.bytes_served", unit: "By", description: "Response payload size in bytes.");
    }

    internal void RecordCacheHit(double elapsedMs, long bytes)
    {
        _cacheHits.Add(1);
        _durationMs.Record(elapsedMs);
        _bytesServed.Record(bytes);
    }

    internal void RecordCacheMiss(double elapsedMs, long bytes)
    {
        _cacheMisses.Add(1);
        _durationMs.Record(elapsedMs);
        _bytesServed.Record(bytes);
    }

    internal void RecordOriginal(double elapsedMs, long bytes)
    {
        _originalsServed.Add(1);
        _durationMs.Record(elapsedMs);
        _bytesServed.Record(bytes);
    }

    internal void RecordError(int statusCode)
        => _errors.Add(1, new KeyValuePair<string, object?>("http.status_code", statusCode));

    /// <inheritdoc />
    public void Dispose() => _meter.Dispose();
}
