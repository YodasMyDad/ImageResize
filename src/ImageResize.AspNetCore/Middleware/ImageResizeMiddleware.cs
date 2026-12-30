using System.Diagnostics;
using System.Globalization;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageResize.AspNetCore.Middleware;

/// <summary>
/// ASP.NET Core middleware serving on-the-fly resized and disk-cached images for configured content roots.
/// </summary>
public sealed partial class ImageResizeMiddleware(
    RequestDelegate next,
    IOptions<ImageResizeOptions> opts,
    IImageResizerService svc,
    ImageResizeMetrics metrics,
    ILogger<ImageResizeMiddleware> log)
{
    /// <summary>Processes an incoming HTTP request.</summary>
    public async Task InvokeAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var config = opts.Value;
        if (!config.EnableMiddleware)
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        // Only intercept GET and HEAD requests.
        var isGet = HttpMethods.IsGet(ctx.Request.Method);
        var isHead = HttpMethods.IsHead(ctx.Request.Method);
        if (!isGet && !isHead)
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        var requestPath = ctx.Request.Path.Value?.TrimStart('/') ?? string.Empty;
        if (string.IsNullOrEmpty(requestPath))
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        if (!MatchesContentRoot(requestPath, config.ContentRoots))
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        var ext = Path.GetExtension(requestPath);
        if (string.IsNullOrEmpty(ext) || !IsAllowedExtension(ext, config.AllowedExtensions))
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        using var _ = log.BeginScope(new Dictionary<string, object?>
        {
            ["TraceId"] = ctx.TraceIdentifier,
            ["RequestPath"] = requestPath
        });

        var sw = Stopwatch.StartNew();

        if (!TryParseQueryParameters(ctx.Request, config, out var resizeOptions, out var hasTransformParams, out var negotiatedViaAccept, out var problem))
        {
            LogInvalidParameters(log, requestPath, problem!);
            metrics.RecordError(StatusCodes.Status400BadRequest);
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            if (!isHead)
                await ctx.Response.WriteAsync(problem!, ctx.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (!hasTransformParams)
        {
            await ServeOriginalImageAsync(ctx, requestPath, isHead, sw).ConfigureAwait(false);
            return;
        }

        try
        {
            var result = await svc.EnsureResizedAsync(requestPath, resizeOptions!, ctx.RequestAborted)
                .ConfigureAwait(false);

            ApplyCacheHeaders(ctx.Response, result.CachedPath, negotiatedViaAccept);

            if (ClientHasFreshCopy(ctx.Request, result.CachedPath))
            {
                ctx.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }

            ctx.Response.ContentType = result.ContentType;

            await using var fs = File.OpenRead(result.CachedPath);
            ctx.Response.ContentLength = fs.Length;
            if (!isHead)
                await fs.CopyToAsync(ctx.Response.Body, ctx.RequestAborted).ConfigureAwait(false);

            sw.Stop();
            if (result.CacheHit)
                metrics.RecordCacheHit(sw.Elapsed.TotalMilliseconds, fs.Length);
            else
                metrics.RecordCacheMiss(sw.Elapsed.TotalMilliseconds, fs.Length);

            LogServedResized(log, result.CachedPath, fs.Length);
        }
        catch (FileNotFoundException)
        {
            metrics.RecordError(StatusCodes.Status404NotFound);
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogPathSecurityFailure(log, requestPath, ex);
            metrics.RecordError(StatusCodes.Status403Forbidden);
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected.
        }
        catch (ImageTooLargeException ex)
        {
            LogPayloadTooLarge(log, requestPath, ex);
            metrics.RecordError(StatusCodes.Status413PayloadTooLarge);
            ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        }
        catch (UnsupportedImageFormatException ex)
        {
            LogUnsupportedFormat(log, requestPath, ex);
            metrics.RecordError(StatusCodes.Status415UnsupportedMediaType);
            ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
        }
        catch (InvalidOperationException ex)
        {
            LogBadImageInput(log, requestPath, ex);
            metrics.RecordError(StatusCodes.Status400BadRequest);
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
        catch (IOException ex)
        {
            LogIoError(log, requestPath, ex);
            metrics.RecordError(StatusCodes.Status500InternalServerError);
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
    }

    internal static bool MatchesContentRoot(string requestPath, IReadOnlyList<string> contentRoots)
    {
        foreach (var root in contentRoots)
        {
            var trimmed = root.Trim('/');
            if (trimmed.Length == 0)
                continue;

            if (requestPath.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
                requestPath.StartsWith(trimmed + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAllowedExtension(string ext, IReadOnlyList<string> allowed)
    {
        foreach (var item in allowed)
        {
            if (string.Equals(item, ext, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool TryParseQueryParameters(
        HttpRequest request,
        ImageResizeOptions config,
        out ResizeOptions? resizeOptions,
        out bool hasTransformParams,
        out bool negotiatedViaAccept,
        out string? problem)
    {
        resizeOptions = null;
        hasTransformParams = false;
        negotiatedViaAccept = false;
        problem = null;

        if (!TryParseOptionalInt(request.Query, "width", out var width, out problem))
            return false;
        if (!TryParseOptionalInt(request.Query, "height", out var height, out problem))
            return false;
        if (!TryParseOptionalInt(request.Query, "quality", out var quality, out problem))
            return false;

        var mode = ResizeMode.Fit;
        var hasMode = false;
        if (config.AllowModeQueryParam && request.Query.TryGetValue("mode", out var modeValues) && !string.IsNullOrWhiteSpace(modeValues.ToString()))
        {
            hasMode = true;
            if (!TryParseResizeMode(modeValues.ToString(), out mode))
            {
                problem = "mode must be one of: fit, crop, pad, stretch";
                return false;
            }
        }

        var outputFormat = OutputFormat.KeepOriginal;
        var hasFormat = false;
        if (config.AllowFormatQueryParam && request.Query.TryGetValue("format", out var fmtValues) && !string.IsNullOrWhiteSpace(fmtValues.ToString()))
        {
            hasFormat = true;
            if (!FormatUtilities.TryParseOutputFormat(fmtValues.ToString(), out outputFormat))
            {
                problem = "format must be one of: jpg, jpeg, png, webp, avif, bmp, gif, tiff";
                return false;
            }
        }
        else if (config.EnableFormatNegotiation &&
                 request.Headers.Accept.ToString().Contains("image/webp", StringComparison.OrdinalIgnoreCase))
        {
            outputFormat = OutputFormat.Webp;
            negotiatedViaAccept = true;
        }

        hasTransformParams = width.HasValue || height.HasValue || quality.HasValue || hasFormat || hasMode || negotiatedViaAccept;
        if (!hasTransformParams)
            return true;

        if (width.HasValue && (width < config.Bounds.MinWidth || width > config.Bounds.MaxWidth))
        {
            problem = $"width must be between {config.Bounds.MinWidth} and {config.Bounds.MaxWidth}";
            return false;
        }

        if (height.HasValue && (height < config.Bounds.MinHeight || height > config.Bounds.MaxHeight))
        {
            problem = $"height must be between {config.Bounds.MinHeight} and {config.Bounds.MaxHeight}";
            return false;
        }

        if (quality.HasValue && (quality < config.Bounds.MinQuality || quality > config.Bounds.MaxQuality))
        {
            problem = $"quality must be between {config.Bounds.MinQuality} and {config.Bounds.MaxQuality}";
            return false;
        }

        resizeOptions = new ResizeOptions(
            Width: width,
            Height: height,
            Quality: quality,
            Mode: mode,
            OutputFormat: outputFormat);

        return true;
    }

    private static bool TryParseOptionalInt(IQueryCollection query, string name, out int? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!query.TryGetValue(name, out var rawValues))
            return true;

        var raw = rawValues.ToString();
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        problem = $"{name} must be a valid integer";
        return false;
    }

    private static bool TryParseResizeMode(string raw, out ResizeMode mode)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "fit":
                mode = ResizeMode.Fit;
                return true;
            case "crop" or "fill" or "fillcrop":
                mode = ResizeMode.FillCrop;
                return true;
            case "pad" or "contain":
                mode = ResizeMode.Pad;
                return true;
            case "stretch":
                mode = ResizeMode.Stretch;
                return true;
            default:
                mode = ResizeMode.Fit;
                return false;
        }
    }

    private static bool ClientHasFreshCopy(HttpRequest request, string filePath)
    {
        if (request.Headers.TryGetValue("If-None-Match", out var etag) &&
            !string.IsNullOrEmpty(etag) &&
            etag.ToString().Contains(HashingUtilities.ComputeFileETag(filePath), StringComparison.Ordinal))
        {
            return true;
        }

        if (request.Headers.TryGetValue("If-Modified-Since", out var ifModified) &&
            !string.IsNullOrEmpty(ifModified) &&
            LastModifiedMatches(ifModified.ToString(), filePath))
        {
            return true;
        }

        return false;
    }

    private static bool LastModifiedMatches(string ifModified, string filePath)
    {
        if (!DateTime.TryParse(
                ifModified,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var clientDate))
        {
            return false;
        }

        var fileDate = File.GetLastWriteTimeUtc(filePath);
        var fileDateSecond = new DateTime(
            fileDate.Year, fileDate.Month, fileDate.Day,
            fileDate.Hour, fileDate.Minute, fileDate.Second, DateTimeKind.Utc);
        return clientDate >= fileDateSecond;
    }

    private void ApplyCacheHeaders(HttpResponse response, string filePath, bool negotiatedViaAccept)
    {
        var rc = opts.Value.ResponseCache;
        if (rc.SendETag)
            response.Headers.ETag = HashingUtilities.ComputeFileETag(filePath);

        if (rc.SendLastModified)
            response.Headers.LastModified = File.GetLastWriteTimeUtc(filePath).ToString("R", CultureInfo.InvariantCulture);

        response.Headers.CacheControl = $"public, max-age={rc.ClientCacheSeconds}";

        if (negotiatedViaAccept)
            response.Headers.Vary = "Accept";
    }

    private async Task ServeOriginalImageAsync(HttpContext ctx, string relativePath, bool isHead, Stopwatch sw)
    {
        try
        {
            var originalPath = PathSecurity.ResolveSafePath(opts.Value.WebRoot, relativePath);
            if (!File.Exists(originalPath))
            {
                metrics.RecordError(StatusCodes.Status404NotFound);
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var fileInfo = new FileInfo(originalPath);
            ApplyCacheHeaders(ctx.Response, originalPath, negotiatedViaAccept: false);

            if (ClientHasFreshCopy(ctx.Request, originalPath))
            {
                ctx.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }

            ctx.Response.ContentType = FormatUtilities.GetMimeTypeFromPath(originalPath);
            ctx.Response.ContentLength = fileInfo.Length;

            if (!isHead)
            {
                await using var fs = File.OpenRead(originalPath);
                await fs.CopyToAsync(ctx.Response.Body, ctx.RequestAborted).ConfigureAwait(false);
            }

            sw.Stop();
            metrics.RecordOriginal(sw.Elapsed.TotalMilliseconds, fileInfo.Length);
            LogServedOriginal(log, originalPath, fileInfo.Length);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogPathSecurityFailure(log, relativePath, ex);
            metrics.RecordError(StatusCodes.Status403Forbidden);
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
        }
        catch (IOException ex)
        {
            LogIoError(log, relativePath, ex);
            metrics.RecordError(StatusCodes.Status500InternalServerError);
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning, Message = "Invalid resize parameters for {Path}: {Problem}")]
    private static partial void LogInvalidParameters(ILogger logger, string path, string problem);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Debug, Message = "Served resized image {Path} ({Size} bytes)")]
    private static partial void LogServedResized(ILogger logger, string path, long size);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "Served original image {Path} ({Size} bytes)")]
    private static partial void LogServedOriginal(ILogger logger, string path, long size);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning, Message = "Path traversal or permission error for {Path}")]
    private static partial void LogPathSecurityFailure(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Warning, Message = "Source image exceeded safety limits for {Path}")]
    private static partial void LogPayloadTooLarge(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "Unsupported image format for {Path}")]
    private static partial void LogUnsupportedFormat(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Warning, Message = "Bad image input for {Path}")]
    private static partial void LogBadImageInput(ILogger logger, string path, Exception ex);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Error, Message = "I/O error handling image request {Path}")]
    private static partial void LogIoError(ILogger logger, string path, Exception ex);
}
