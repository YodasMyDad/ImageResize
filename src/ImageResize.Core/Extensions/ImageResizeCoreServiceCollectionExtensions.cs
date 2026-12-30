using ImageResize.Core.Batch;
using ImageResize.Core.Cache;
using ImageResize.Core.Codecs;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ImageResize.Core.Extensions;

/// <summary>
/// Dependency-injection registration helpers for the pure <c>ImageResize.Core</c> engine
/// (usable in console apps, workers, desktop sidecars, MAUI, and ASP.NET Core).
/// </summary>
public static class ImageResizeCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers core ImageResize services (<see cref="SkiaCodec"/>, <see cref="FileSystemImageCache"/>,
    /// <see cref="IImageResizerService"/>, <see cref="BatchImageProcessor"/>, and startup options validation).
    /// </summary>
    public static IServiceCollection AddImageResizeCore(
        this IServiceCollection services,
        Action<ImageResizeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<ImageResizeOptions>()
            .ValidateOnStart();

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ImageResizeOptions>, ImageResizeOptionsValidator>());

        services.TryAddSingleton<SkiaCodec>();
        services.TryAddSingleton<IImageCache, FileSystemImageCache>();
        services.TryAddSingleton<IImageCodec>(sp => sp.GetRequiredService<SkiaCodec>());
        services.TryAddSingleton<IImageResizerService, ImageResizerService>();
        services.TryAddSingleton<BatchImageProcessor>();

        if (configure is not null)
            services.Configure(configure);

        return services;
    }
}
