using ImageResize.AspNetCore.Middleware;
using ImageResize.Core.Cache;
using ImageResize.Core.Configuration;
using ImageResize.Core.Extensions;
using ImageResize.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ImageResize.AspNetCore.Extensions;

/// <summary>
/// ASP.NET Core dependency-injection and pipeline extensions for ImageResize.
/// </summary>
public static class ImageResizeServiceCollectionExtensions
{
    /// <summary>
    /// Adds ImageResize services with environment defaults applied first, then bound to the
    /// <c>ImageResize</c> configuration section, and finally overridden by an optional delegate.
    /// </summary>
    public static IServiceCollection AddImageResize(
        this WebApplicationBuilder builder,
        Action<ImageResizeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.Services.AddImageResize(
            builder.Environment,
            builder.Configuration.GetSection("ImageResize"),
            configure);
    }

    /// <summary>
    /// Adds ImageResize services using host environment defaults for <see cref="ImageResizeOptions.WebRoot"/>
    /// and <see cref="ImageResizeOptions.CacheRoot"/>.
    /// </summary>
    public static IServiceCollection AddImageResize(
        this IServiceCollection services,
        IWebHostEnvironment environment,
        IConfiguration? configurationSection = null,
        Action<ImageResizeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        // Apply environment defaults FIRST so appsettings.json and explicit delegates override cleanly.
        var defaultWebRoot = string.IsNullOrWhiteSpace(environment.WebRootPath)
            ? Path.Combine(environment.ContentRootPath, "wwwroot")
            : environment.WebRootPath;

        services.AddImageResize(options =>
        {
            options.WebRoot = defaultWebRoot;
            options.CacheRoot = Path.Combine(defaultWebRoot, "_imgcache");
        });

        if (configurationSection is not null)
            services.Configure<ImageResizeOptions>(configurationSection);

        if (configure is not null)
            services.Configure(configure);

        return services;
    }

    /// <summary>
    /// Adds ImageResize services, OpenTelemetry metrics, and startup cache-pruning hosted service.
    /// </summary>
    public static IServiceCollection AddImageResize(
        this IServiceCollection services,
        Action<ImageResizeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddImageResizeCore(configure);
        services.TryAddSingleton<ImageResizeMetrics>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, CachePruningHostedService>());

        return services;
    }

    /// <summary>
    /// Adds <see cref="ImageResizeMiddleware"/> to the ASP.NET Core request pipeline.
    /// Register before <c>UseStaticFiles()</c> / <c>MapStaticAssets()</c> and routing.
    /// </summary>
    public static IApplicationBuilder UseImageResize(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<ImageResizeMiddleware>();
    }
}

internal sealed class CachePruningHostedService(IImageCache cache) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (cache is FileSystemImageCache fsCache)
            return Task.Run(fsCache.PruneCacheOnStartup, cancellationToken);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
