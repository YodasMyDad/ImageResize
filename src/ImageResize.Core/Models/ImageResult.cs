using System.Globalization;
using ImageResize.Core.Utilities;

namespace ImageResize.Core.Models;

/// <summary>
/// Result of an in-memory image load or resize operation with stream data and metadata.
/// </summary>
public sealed class ImageResult : IDisposable, IAsyncDisposable
{
    /// <summary>The image data stream positioned at the beginning.</summary>
    public Stream Stream { get; }

    /// <summary>Current width of the image in pixels.</summary>
    public int Width { get; }

    /// <summary>Current height of the image in pixels.</summary>
    public int Height { get; }

    /// <summary>MIME content type of the image.</summary>
    public string ContentType { get; }

    /// <summary>Size of the image data in bytes.</summary>
    public long FileSize { get; }

    /// <summary>Canonical file extension derived from <see cref="ContentType"/>.</summary>
    public string FileExtension { get; }

    /// <summary>Human-readable image format label (for example <c>JPEG</c>, <c>PNG</c>, <c>WebP</c>).</summary>
    public string Format { get; }

    /// <summary>Original width before processing.</summary>
    public int OriginalWidth { get; }

    /// <summary>Original height before processing.</summary>
    public int OriginalHeight { get; }

    /// <summary>Quality value used for lossy encoding, if applicable.</summary>
    public int? Quality { get; }

    /// <summary>Whether the image was re-encoded or transformed.</summary>
    public bool IsProcessed { get; }

    /// <summary>Aspect ratio (<c>Width / Height</c>), or <c>0</c> if invalid.</summary>
    public double AspectRatio => Width > 0 && Height > 0 ? (double)Width / Height : 0;

    /// <summary>Whether the image is wider than it is tall.</summary>
    public bool IsLandscape => Width > Height;

    /// <summary>Whether the image is taller than it is wide.</summary>
    public bool IsPortrait => Height > Width;

    /// <summary>Whether width equals height.</summary>
    public bool IsSquare => Width == Height;

    /// <summary>Human-readable byte size (for example <c>1.2 MB</c>).</summary>
    public string FileSizeHumanReadable => FormatByteSize(FileSize);

    /// <summary>Total pixel count (<c>Width × Height</c>).</summary>
    public long PixelCount => (long)Width * Height;

    /// <summary>Whether the output dimensions differ from the original dimensions.</summary>
    public bool WasResized => Width != OriginalWidth || Height != OriginalHeight;

    /// <summary>Creates an <see cref="ImageResult"/> with basic metadata.</summary>
    public ImageResult(Stream stream, int width, int height, string contentType)
        : this(
            stream,
            width,
            height,
            contentType,
            stream.CanSeek ? stream.Length : 0,
            FormatUtilities.GetExtensionFromMime(contentType),
            FormatUtilities.GetFormatNameFromMime(contentType),
            width,
            height,
            null,
            false)
    {
    }

    /// <summary>Creates an <see cref="ImageResult"/> with complete metadata.</summary>
    public ImageResult(
        Stream stream,
        int width,
        int height,
        string contentType,
        long fileSize,
        string fileExtension,
        string format,
        int originalWidth,
        int originalHeight,
        int? quality,
        bool isProcessed)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        Width = width;
        Height = height;
        ContentType = contentType ?? throw new ArgumentNullException(nameof(contentType));
        FileSize = fileSize;
        FileExtension = fileExtension ?? throw new ArgumentNullException(nameof(fileExtension));
        Format = format ?? throw new ArgumentNullException(nameof(format));
        OriginalWidth = originalWidth;
        OriginalHeight = originalHeight;
        Quality = quality;
        IsProcessed = isProcessed;
    }

    /// <summary>
    /// Creates an independent copy of this <see cref="ImageResult"/> backed by a fresh <see cref="MemoryStream"/>.
    /// </summary>
    public async Task<ImageResult> CloneAsync(CancellationToken ct = default)
    {
        var clonedStream = new MemoryStream();
        try
        {
            if (Stream.CanSeek)
                Stream.Position = 0;

            await Stream.CopyToAsync(clonedStream, ct).ConfigureAwait(false);
            clonedStream.Position = 0;

            if (Stream.CanSeek)
                Stream.Position = 0;

            return new ImageResult(
                clonedStream,
                Width,
                Height,
                ContentType,
                clonedStream.Length,
                FileExtension,
                Format,
                OriginalWidth,
                OriginalHeight,
                Quality,
                IsProcessed);
        }
        catch
        {
            await clonedStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stream.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Stream.DisposeAsync();

    /// <summary>Formats a byte count as a human-readable string (for example <c>1.25 MB</c>).</summary>
    public static string FormatByteSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var order = 0;
        double size = Math.Max(0, bytes);

        while (size >= 1024 && order < units.Length - 1)
        {
            order++;
            size /= 1024;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{size:0.##} {units[order]}");
    }
}
