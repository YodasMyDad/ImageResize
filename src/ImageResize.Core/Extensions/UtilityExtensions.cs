using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;

namespace ImageResize.Core.Extensions;

/// <summary>
/// Ergonomic stream and service helper extensions for common resizing workflows.
/// </summary>
public static class UtilityExtensions
{
    /// <summary>
    /// Probes an image stream and resizes it down if either width or height exceeds <paramref name="maxDimension"/>.
    /// Safe for both seekable and non-seekable streams with no memory leaks.
    /// </summary>
    public static async Task<ImageResult> OverMaxSizeCheckAsync(
        this Stream imageStream,
        int maxDimension,
        IImageResizerService resizerService,
        string? contentType = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        ArgumentNullException.ThrowIfNull(resizerService);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);

        var (workingStream, ownsWorkingStream) = await EnsureSeekableAsync(imageStream, ct).ConfigureAwait(false);
        var transferredOwnership = false;

        try
        {
            var probe = await resizerService.ProbeAsync(workingStream, ct).ConfigureAwait(false);
            workingStream.Position = 0;

            var maxCurrentDimension = Math.Max(probe.Width, probe.Height);
            if (maxCurrentDimension <= maxDimension)
            {
                var detectedType = probe.ContentType is not "application/octet-stream"
                    ? probe.ContentType
                    : contentType ?? probe.ContentType;

                transferredOwnership = true;
                return new ImageResult(
                    workingStream,
                    probe.Width,
                    probe.Height,
                    detectedType,
                    workingStream.Length,
                    FormatUtilities.GetExtensionFromMime(detectedType),
                    FormatUtilities.GetFormatNameFromMime(detectedType),
                    probe.Width,
                    probe.Height,
                    null,
                    isProcessed: false);
            }

            var options = new ResizeOptions(Width: maxDimension, Height: maxDimension, AllowUpscale: false);
            var (resizedStream, resultContentType, resultWidth, resultHeight) =
                await resizerService.ResizeToStreamAsync(workingStream, contentType ?? probe.ContentType, options, ct)
                    .ConfigureAwait(false);

            return new ImageResult(
                resizedStream,
                resultWidth,
                resultHeight,
                resultContentType,
                resizedStream.CanSeek ? resizedStream.Length : 0,
                FormatUtilities.GetExtensionFromMime(resultContentType),
                FormatUtilities.GetFormatNameFromMime(resultContentType),
                probe.Width,
                probe.Height,
                options.Quality,
                isProcessed: true);
        }
        finally
        {
            if (ownsWorkingStream && !transferredOwnership)
                await workingStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Probes an image stream and resizes it down if its total pixel count (<c>width × height</c>)
    /// exceeds <paramref name="maxPixelCount"/>.
    /// </summary>
    public static async Task<ImageResult> OverMaxSizeCheckByPixelCountAsync(
        this Stream imageStream,
        long maxPixelCount,
        IImageResizerService resizerService,
        string? contentType = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        ArgumentNullException.ThrowIfNull(resizerService);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPixelCount);

        var (workingStream, ownsWorkingStream) = await EnsureSeekableAsync(imageStream, ct).ConfigureAwait(false);
        var transferredOwnership = false;

        try
        {
            var probe = await resizerService.ProbeAsync(workingStream, ct).ConfigureAwait(false);
            workingStream.Position = 0;

            var totalPixels = (long)probe.Width * probe.Height;
            if (totalPixels <= maxPixelCount)
            {
                var detectedType = probe.ContentType is not "application/octet-stream"
                    ? probe.ContentType
                    : contentType ?? probe.ContentType;

                transferredOwnership = true;
                return new ImageResult(
                    workingStream,
                    probe.Width,
                    probe.Height,
                    detectedType,
                    workingStream.Length,
                    FormatUtilities.GetExtensionFromMime(detectedType),
                    FormatUtilities.GetFormatNameFromMime(detectedType),
                    probe.Width,
                    probe.Height,
                    null,
                    isProcessed: false);
            }

            var (newWidth, newHeight) = ResizeMath.CalculatePixelBudgetSize(probe.Width, probe.Height, maxPixelCount);
            var options = new ResizeOptions(Width: newWidth, Height: newHeight, AllowUpscale: false);

            var (resizedStream, resultContentType, resultWidth, resultHeight) =
                await resizerService.ResizeToStreamAsync(workingStream, contentType ?? probe.ContentType, options, ct)
                    .ConfigureAwait(false);

            return new ImageResult(
                resizedStream,
                resultWidth,
                resultHeight,
                resultContentType,
                resizedStream.CanSeek ? resizedStream.Length : 0,
                FormatUtilities.GetExtensionFromMime(resultContentType),
                FormatUtilities.GetFormatNameFromMime(resultContentType),
                probe.Width,
                probe.Height,
                options.Quality,
                isProcessed: true);
        }
        finally
        {
            if (ownsWorkingStream && !transferredOwnership)
                await workingStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Saves an <see cref="ImageResult"/> to a file on disk.
    /// </summary>
    public static async Task SaveAsync(this ImageResult imageResult, string filePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(imageResult);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        await using var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        if (imageResult.Stream.CanSeek)
            imageResult.Stream.Position = 0;

        await imageResult.Stream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
        await fileStream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Probes a stream and wraps it in an <see cref="ImageResult"/>. Buffers non-seekable streams safely.
    /// </summary>
    public static async Task<ImageResult> LoadAsync(
        this Stream stream,
        IImageResizerService resizerService,
        string? contentType = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(resizerService);

        var (workingStream, ownsWorkingStream) = await EnsureSeekableAsync(stream, ct).ConfigureAwait(false);
        try
        {
            var probe = await resizerService.ProbeAsync(workingStream, ct).ConfigureAwait(false);
            workingStream.Position = 0;

            var finalType = probe.ContentType is not "application/octet-stream"
                ? probe.ContentType
                : contentType ?? probe.ContentType;

            return new ImageResult(
                workingStream,
                probe.Width,
                probe.Height,
                finalType,
                workingStream.Length,
                FormatUtilities.GetExtensionFromMime(finalType),
                FormatUtilities.GetFormatNameFromMime(finalType),
                probe.Width,
                probe.Height,
                null,
                isProcessed: false);
        }
        catch
        {
            if (ownsWorkingStream)
                await workingStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Resizes an image stream to a target width while preserving aspect ratio.</summary>
    public static Task<ImageResult> ResizeToWidthAsync(
        this IImageResizerService resizerService,
        Stream stream,
        int width,
        int? quality = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resizerService);
        return resizerService.ResizeAsync(stream, null, new ResizeOptions(Width: width, Height: null, Quality: quality), ct);
    }

    /// <summary>Resizes an image stream to a target height while preserving aspect ratio.</summary>
    public static Task<ImageResult> ResizeToHeightAsync(
        this IImageResizerService resizerService,
        Stream stream,
        int height,
        int? quality = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resizerService);
        return resizerService.ResizeAsync(stream, null, new ResizeOptions(Width: null, Height: height, Quality: quality), ct);
    }

    /// <summary>Resizes an image stream to fit within the specified box while preserving aspect ratio.</summary>
    public static Task<ImageResult> ResizeToFitAsync(
        this IImageResizerService resizerService,
        Stream stream,
        int width,
        int height,
        int? quality = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resizerService);
        return resizerService.ResizeAsync(stream, null, new ResizeOptions(Width: width, Height: height, Quality: quality), ct);
    }

    /// <summary>Creates a square thumbnail (defaults to 300×300 fit at quality 82).</summary>
    public static Task<ImageResult> CreateThumbnailAsync(
        this IImageResizerService resizerService,
        Stream stream,
        int size = 300,
        int? quality = 82,
        ResizeMode mode = ResizeMode.Fit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resizerService);
        return resizerService.ResizeAsync(stream, null, new ResizeOptions(Width: size, Height: size, Quality: quality, Mode: mode), ct);
    }

    private static async Task<(Stream Stream, bool OwnsStream)> EnsureSeekableAsync(Stream input, CancellationToken ct)
    {
        if (input.CanSeek)
        {
            input.Position = 0;
            return (input, false);
        }

        var ms = new MemoryStream();
        try
        {
            await input.CopyToAsync(ms, ct).ConfigureAwait(false);
            ms.Position = 0;
            return (ms, true);
        }
        catch
        {
            await ms.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
