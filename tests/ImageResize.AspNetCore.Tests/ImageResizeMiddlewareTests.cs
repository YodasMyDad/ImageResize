using System.Net;
using System.Net.Http.Headers;
using ImageResize.AspNetCore.Extensions;
using ImageResize.Core.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ImageResize.AspNetCore.Tests;

[TestFixture]
public sealed class ImageResizeMiddlewareTests
{
    private string _tempDir = null!;
    private string _webRoot = null!;
    private string _cacheRoot = null!;
    private string _secretSibling = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ImageResize.AspNetCore.Tests.{Guid.NewGuid():N}");
        _webRoot = Path.Combine(_tempDir, "wwwroot");
        _cacheRoot = Path.Combine(_tempDir, "_imgcache");
        _secretSibling = Path.Combine(_tempDir, "wwwroot_secrets");
        Directory.CreateDirectory(Path.Combine(_webRoot, "images"));
        Directory.CreateDirectory(_secretSibling);

        WriteSamplePng(Path.Combine(_webRoot, "images", "hero.png"), 600, 400);
        WriteSamplePng(Path.Combine(_secretSibling, "secret.png"), 100, 100);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
    }

    private static void WriteSamplePng(string path, int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.DeepSkyBlue);
        using var pixmap = bmp.PeekPixels();
        using var ms = new SKDynamicMemoryWStream();
        pixmap.Encode(ms, new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6)).ShouldBeTrue();
        using var data = ms.DetachAsData();
        File.WriteAllBytes(path, data.ToArray());
    }

    private async Task<IHost> StartServerAsync(Action<ImageResizeOptions>? configure = null)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddImageResize(o =>
                    {
                        o.WebRoot = _webRoot;
                        o.CacheRoot = _cacheRoot;
                        configure?.Invoke(o);
                    });
                });
                webBuilder.Configure(app =>
                {
                    app.UseImageResize();
                    app.Run(async ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status200OK;
                        await ctx.Response.WriteAsync($"PASS-THROUGH:{ctx.Request.Method}:{ctx.Request.Path}");
                    });
                });
            })
            .Build();

        await host.StartAsync();
        return host;
    }

    [Test]
    public async Task Get_ValidResize_ReturnsResizedImageWithValidCacheHeadersAndNoBogusVary()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var response = await client.GetAsync("/images/hero.png?width=300");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("image/png");
        response.Headers.ETag.ShouldNotBeNull();
        response.Headers.CacheControl.ShouldNotBeNull();
        response.Headers.Vary.ShouldBeEmpty(); // No invalid "Vary: width, height, quality"

        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var decoded = SKBitmap.Decode(bytes);
        decoded.Width.ShouldBe(300);
        decoded.Height.ShouldBe(200);
    }

    [Test]
    public async Task Get_IfNoneMatch_Returns304WithRequiredCacheHeaders()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var first = await client.GetAsync("/images/hero.png?width=200");
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var etag = first.Headers.ETag!;

        using var req = new HttpRequestMessage(HttpMethod.Get, "/images/hero.png?width=200");
        req.Headers.IfNoneMatch.Add(etag);
        var second = await client.SendAsync(req);

        second.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        second.Headers.ETag.ShouldBe(etag);
        second.Headers.CacheControl.ShouldNotBeNull();
        (await second.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task Head_ReturnsHeadersAndContentLengthWithoutBody()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        using var req = new HttpRequestMessage(HttpMethod.Head, "/images/hero.png?width=200");
        var resp = await client.SendAsync(req);

        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        resp.Content.Headers.ContentLength.ShouldNotBeNull();
        resp.Content.Headers.ContentLength!.Value.ShouldBeGreaterThan(0);
        (await resp.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task Post_PassesThroughToDownstreamMiddleware()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        using var content = new StringContent("test");
        var resp = await client.PostAsync("/images/hero.png?width=200", content);
        var text = await resp.Content.ReadAsStringAsync();

        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        text.ShouldStartWith("PASS-THROUGH:POST:");
    }

    [TestCase("/images/hero.png?width=abc")]
    [TestCase("/images/hero.png?height=notanint")]
    [TestCase("/images/hero.png?width=99999")]
    [TestCase("/images/hero.png?width=200&mode=invalid")]
    [TestCase("/images/hero.png?width=200&format=bogus")]
    public async Task Get_InvalidQueryParameters_Returns400BadRequest(string url)
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var resp = await client.GetAsync(url);
        resp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task Get_FormatConversionAndCropMode_ReturnsExpectedWebp()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var resp = await client.GetAsync("/images/hero.png?width=150&height=150&mode=crop&format=webp&quality=80");
        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        resp.Content.Headers.ContentType?.MediaType.ShouldBe("image/webp");

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        using var decoded = SKBitmap.Decode(bytes);
        decoded.Width.ShouldBe(150);
        decoded.Height.ShouldBe(150);
    }

    [Test]
    public async Task Get_AcceptWebpNegotiation_ServesWebpAndVaryAccept()
    {
        using var host = await StartServerAsync(o => o.EnableFormatNegotiation = true);
        var client = host.GetTestClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/images/hero.png?width=200");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/webp"));
        var resp = await client.SendAsync(req);

        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        resp.Content.Headers.ContentType?.MediaType.ShouldBe("image/webp");
        resp.Headers.Vary.ShouldContain("Accept");
    }

    [Test]
    public async Task Get_UnsupportedFormatOnSkia_Returns415UnsupportedMediaType()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var resp = await client.GetAsync("/images/hero.png?width=100&format=gif");
        resp.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
    }

    [Test]
    public async Task Get_DecompressionBombExceeded_Returns413PayloadTooLarge()
    {
        using var host = await StartServerAsync(o => o.MaxSourcePixels = 10_000);
        var client = host.GetTestClient();

        var resp = await client.GetAsync("/images/hero.png?width=100");
        resp.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
    }

    [Test]
    public async Task Get_PathTraversalSiblingPrefix_Returns403Forbidden()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        // Encoded traversal attempting sibling prefix escape: /images/../../wwwroot_secrets/secret.png
        var resp = await client.GetAsync("/images/..%2F..%2Fwwwroot_secrets%2Fsecret.png?width=50");
        ((int)resp.StatusCode).ShouldBeOneOf(StatusCodes.Status403Forbidden, StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);
        resp.StatusCode.ShouldNotBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Get_NonMatchingContentRootPrefix_PassesThrough()
    {
        using var host = await StartServerAsync();
        var client = host.GetTestClient();

        var resp = await client.GetAsync("/imageshack/photo.png?width=100");
        var text = await resp.Content.ReadAsStringAsync();
        text.ShouldStartWith("PASS-THROUGH:GET:/imageshack/photo.png");
    }

    [Test]
    public void AddImageResize_WebApplicationBuilder_RespectsConfigurationOverEnvironmentDefaults()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ImageResize:WebRoot"] = "/custom/webroot",
            ["ImageResize:CacheRoot"] = "/custom/cache",
            ["ImageResize:DefaultQuality"] = "77"
        });

        builder.AddImageResize();
        using var app = builder.Build();
        var resolved = app.Services.GetRequiredService<IOptions<ImageResizeOptions>>().Value;

        resolved.WebRoot.ShouldBe("/custom/webroot");
        resolved.CacheRoot.ShouldBe("/custom/cache");
        resolved.DefaultQuality.ShouldBe(77);
    }
}
