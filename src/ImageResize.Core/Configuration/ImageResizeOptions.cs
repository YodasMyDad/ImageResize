namespace ImageResize.Core.Configuration;

/// <summary>
/// Configuration options for ImageResize services, codecs, caching, and middleware.
/// </summary>
public sealed class ImageResizeOptions
{
    /// <summary>Whether the ASP.NET Core middleware is active. Defaults to <c>true</c>.</summary>
    public bool EnableMiddleware { get; set; } = true;

    /// <summary>URL path prefixes monitored by the middleware (for example <c>img</c>, <c>images</c>, <c>media</c>).</summary>
    public List<string> ContentRoots { get; set; } = ["img", "images", "media"];

    /// <summary>Root directory on disk where original images live (typically <c>wwwroot</c>).</summary>
    public string WebRoot { get; set; } = "wwwroot";

    /// <summary>Root directory on disk where resized derivatives are cached.</summary>
    public string CacheRoot { get; set; } = "wwwroot/_imgcache";

    /// <summary>Whether upscaling beyond original dimensions is allowed by default. Defaults to <c>false</c>.</summary>
    public bool AllowUpscale { get; set; }

    /// <summary>Default lossy encoder quality (1–100) for JPEG, WebP, and AVIF. Defaults to <c>82</c>.</summary>
    public int DefaultQuality { get; set; } = 82;

    /// <summary>Default PNG zlib compression level (0–9). Defaults to <c>6</c>.</summary>
    public int PngCompressionLevel { get; set; } = 6;

    /// <summary>
    /// Maximum accepted compressed input size in bytes. Mitigates memory exhaustion during decode.
    /// Defaults to 256 MiB. Set to <c>0</c> to disable.
    /// </summary>
    public long MaxSourceBytes { get; set; } = 256L * 1024 * 1024;

    /// <summary>
    /// Maximum accepted decoded pixel count (<c>width × height</c>) before allocating pixel buffers.
    /// Mitigates decompression bombs (tiny compressed files expanding to gigabytes of RGBA pixels).
    /// Defaults to 100,000,000 (100 MP). Set to <c>0</c> to disable.
    /// </summary>
    public long MaxSourcePixels { get; set; } = 100_000_000L;

    /// <summary>Whether to allow the middleware <c>?format=</c> query parameter. Defaults to <c>true</c>.</summary>
    public bool AllowFormatQueryParam { get; set; } = true;

    /// <summary>Whether to allow the middleware <c>?mode=</c> query parameter. Defaults to <c>true</c>.</summary>
    public bool AllowModeQueryParam { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, the middleware inspects the HTTP <c>Accept</c> header and serves WebP
    /// automatically when supported by the client and no explicit <c>?format=</c> is requested,
    /// emitting <c>Vary: Accept</c>. Defaults to <c>false</c>.
    /// </summary>
    public bool EnableFormatNegotiation { get; set; }

    /// <summary>Bounds enforced by HTTP middleware query validation.</summary>
    public BoundsOptions Bounds { get; set; } = new();

    /// <summary>Whether to include an XxHash128 hash of the original file contents in the cache key.</summary>
    public bool HashOriginalContent { get; set; }

    /// <summary>Disk cache settings.</summary>
    public CacheOptions Cache { get; set; } = new();

    /// <summary>HTTP response caching header settings.</summary>
    public ResponseCacheOptions ResponseCache { get; set; } = new();

    /// <summary>Allowed file extensions (matched case-insensitively).</summary>
    public List<string> AllowedExtensions { get; set; } =
        [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff", ".avif", ".heic", ".heif"];

    /// <summary>Image codec backend preference.</summary>
    public ImageBackend Backend { get; set; } = ImageBackend.SkiaSharp;

    /// <summary>Validation bounds for width, height, and quality query parameters.</summary>
    public sealed class BoundsOptions
    {
        /// <summary>Minimum accepted width in pixels.</summary>
        public int MinWidth { get; set; } = 16;

        /// <summary>Maximum accepted width in pixels.</summary>
        public int MaxWidth { get; set; } = 4096;

        /// <summary>Minimum accepted height in pixels.</summary>
        public int MinHeight { get; set; } = 16;

        /// <summary>Maximum accepted height in pixels.</summary>
        public int MaxHeight { get; set; } = 4096;

        /// <summary>Minimum accepted quality value (1–100).</summary>
        public int MinQuality { get; set; } = 10;

        /// <summary>Maximum accepted quality value (1–100).</summary>
        public int MaxQuality { get; set; } = 100;
    }

    /// <summary>Disk cache configuration.</summary>
    public sealed class CacheOptions
    {
        /// <summary>Number of two-hex-character directory levels for cache sharding (0–8, default 2).</summary>
        public int FolderSharding { get; set; } = 2;

        /// <summary>When <c>true</c>, prunes cache entries exceeding <see cref="MaxCacheBytes"/> or <see cref="MaxAge"/> at startup.</summary>
        public bool PruneOnStartup { get; set; }

        /// <summary>Soft cap on total cache size in bytes. <c>0</c> means unlimited.</summary>
        public long MaxCacheBytes { get; set; }

        /// <summary>Optional maximum age for cached files pruned on startup.</summary>
        public TimeSpan? MaxAge { get; set; }
    }

    /// <summary>HTTP response caching header settings.</summary>
    public sealed class ResponseCacheOptions
    {
        /// <summary>Value emitted in <c>Cache-Control: public, max-age=...</c> (default 7 days).</summary>
        public int ClientCacheSeconds { get; set; } = 604800;

        /// <summary>Whether to emit an <c>ETag</c> header.</summary>
        public bool SendETag { get; set; } = true;

        /// <summary>Whether to emit a <c>Last-Modified</c> header.</summary>
        public bool SendLastModified { get; set; } = true;
    }
}

/// <summary>
/// Supported image codec backends.
/// </summary>
public enum ImageBackend
{
    /// <summary>Cross-platform SkiaSharp codec (MIT/BSD, default).</summary>
    SkiaSharp = 0,

    /// <summary>Magick.NET codec (Apache 2.0, requires <c>ImageResize.Codecs.Magick</c>).</summary>
    MagickNet = 1,

    /// <summary>Composite codec: SkiaSharp fast path with automatic Magick.NET fallback for HEIC/AVIF/GIF/TIFF/EXIF.</summary>
    Composite = 2
}
