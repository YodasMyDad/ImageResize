using ImageResize.Core.Codecs;
using ImageResize.Core.Configuration;
using ImageResize.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ImageResize.Codecs.Magick;

/// <summary>
/// Dependency-injection helpers for registering <see cref="MagickCodec"/> or <see cref="CompositeImageCodec"/>.
/// </summary>
public static class MagickServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="MagickCodec"/> and replaces the active <see cref="IImageCodec"/> with either
    /// <see cref="CompositeImageCodec"/> (default: SkiaSharp fast path + Magick.NET fallback) or pure
    /// <see cref="MagickCodec"/> when <paramref name="useComposite"/> is <c>false</c>.
    /// </summary>
    public static IServiceCollection AddImageResizeMagickCodec(
        this IServiceCollection services,
        bool useComposite = true)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<SkiaCodec>();
        services.TryAddSingleton<MagickCodec>();
        services.Configure<ImageResizeOptions>(o =>
            o.Backend = useComposite ? ImageBackend.Composite : ImageBackend.MagickNet);

        if (useComposite)
            services.Replace(ServiceDescriptor.Singleton<IImageCodec, CompositeImageCodec>());
        else
            services.Replace(ServiceDescriptor.Singleton<IImageCodec, MagickCodec>());

        return services;
    }
}
