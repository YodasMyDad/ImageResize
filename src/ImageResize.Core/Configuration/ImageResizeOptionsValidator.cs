using Microsoft.Extensions.Options;

namespace ImageResize.Core.Configuration;

/// <summary>
/// Validates <see cref="ImageResizeOptions"/> on startup so misconfiguration fails fast.
/// </summary>
public sealed class ImageResizeOptionsValidator : IValidateOptions<ImageResizeOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ImageResizeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string>? failures = null;
        void Fail(string msg) => (failures ??= []).Add(msg);

        if (options.DefaultQuality is < 1 or > 100)
            Fail($"{nameof(options.DefaultQuality)} must be between 1 and 100.");

        if (options.PngCompressionLevel is < 0 or > 9)
            Fail($"{nameof(options.PngCompressionLevel)} must be between 0 and 9.");

        if (options.MaxSourceBytes < 0)
            Fail($"{nameof(options.MaxSourceBytes)} must be non-negative.");

        if (options.MaxSourcePixels < 0)
            Fail($"{nameof(options.MaxSourcePixels)} must be non-negative.");

        var b = options.Bounds;
        if (b.MinWidth < 1 || b.MaxWidth < b.MinWidth)
            Fail("Bounds: MinWidth must be >= 1 and MaxWidth >= MinWidth.");

        if (b.MinHeight < 1 || b.MaxHeight < b.MinHeight)
            Fail("Bounds: MinHeight must be >= 1 and MaxHeight >= MinHeight.");

        if (b.MinQuality < 1 || b.MaxQuality < b.MinQuality || b.MaxQuality > 100)
            Fail("Bounds: MinQuality/MaxQuality must be within 1..100 and MaxQuality >= MinQuality.");

        if (options.Cache.MaxCacheBytes < 0)
            Fail("Cache.MaxCacheBytes must be non-negative (0 means unlimited).");

        if (options.Cache.FolderSharding is < 0 or > 8)
            Fail("Cache.FolderSharding must be between 0 and 8.");

        if (options.Cache.MaxAge is { } maxAge && maxAge <= TimeSpan.Zero)
            Fail("Cache.MaxAge must be greater than zero when specified.");

        if (options.ResponseCache.ClientCacheSeconds < 0)
            Fail("ResponseCache.ClientCacheSeconds must be non-negative.");

        return failures is null
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
