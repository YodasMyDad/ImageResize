using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImageResize.Core.Batch;
using ImageResize.Core.Models;
using Microsoft.AspNetCore.Builder;
using NUnit.Framework;
using Shouldly;
using SkiaSharp;

namespace ImageResize.Sidecar.Tests;

[TestFixture]
public sealed class SidecarApiAndBatchTests
{
    private const string TestToken = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string AllowedOrigin = "http://tauri.localhost";

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private string _tempDir = null!;
    private string _stateDir = null!;
    private string _imagesDir = null!;
    private WebApplication _app = null!;
    private int _port;
    private HttpClient _client = null!;

    [SetUp]
    public async Task SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ImageResize.Sidecar.Tests.{Guid.NewGuid():N}");
        _stateDir = Path.Combine(_tempDir, "state");
        _imagesDir = Path.Combine(_tempDir, "images");
        Directory.CreateDirectory(_stateDir);
        Directory.CreateDirectory(_imagesDir);

        WriteSamplePng(Path.Combine(_imagesDir, "photo1.png"), 640, 480);
        WriteSamplePng(Path.Combine(_imagesDir, "photo2.png"), 800, 600);

        var origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { AllowedOrigin };
        _app = Program.BuildApp(new SidecarCliOptions(_stateDir, Port: 0, StdinLifeline: false, DevMode: false), TestToken, origins, out var portAccessor);
        await _app.StartAsync();
        _port = portAccessor();
        _port.ShouldBeGreaterThan(0);

        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
        _client.DefaultRequestHeaders.Add("Origin", AllowedOrigin);
    }

    [TearDown]
    public async Task TearDown()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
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
        canvas.Clear(SKColors.MediumSeaGreen);
        using var pixmap = bmp.PeekPixels();
        using var wStream = new SKDynamicMemoryWStream();
        pixmap.Encode(wStream, new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6)).ShouldBeTrue();
        using var data = wStream.DetachAsData();
        File.WriteAllBytes(path, data.ToArray());
    }

    [Test]
    public async Task Security_RejectsMissingToken401_BadOrigin403_BadHost421_AndAllowsCorsPreflight204()
    {
        using var rawClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };

        // 401 without token
        var unauth = await rawClient.GetAsync("/api/health");
        unauth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // 403 disallowed Origin
        using var badOriginReq = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        badOriginReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
        badOriginReq.Headers.Add("Origin", "https://evil.example");
        var forbidden = await rawClient.SendAsync(badOriginReq);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // 421 DNS rebinding Host
        using var badHostReq = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        badHostReq.Headers.Host = $"rebind.evil:{_port}";
        badHostReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
        var badHost = await rawClient.SendAsync(badHostReq);
        badHost.StatusCode.ShouldBe(HttpStatusCode.MisdirectedRequest);

        // 204 valid CORS preflight
        using var preflightReq = new HttpRequestMessage(HttpMethod.Options, "/api/health");
        preflightReq.Headers.Add("Origin", AllowedOrigin);
        preflightReq.Headers.Add("Access-Control-Request-Private-Network", "true");
        var preflight = await rawClient.SendAsync(preflightReq);
        preflight.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        preflight.Headers.GetValues("Access-Control-Allow-Origin").ShouldContain(AllowedOrigin);
    }

    [Test]
    public async Task InspectThumbnailAndPreview_WorkEndToEnd()
    {
        var inspectResp = await _client.PostAsJsonAsync("/api/files/inspect", new { paths = new[] { _imagesDir }, includeSubfolders = true });
        inspectResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var inspected = await inspectResp.Content.ReadFromJsonAsync<List<InspectedImageDto>>(JsonOpts);
        inspected.ShouldNotBeNull();
        inspected.Count.ShouldBe(2);

        var first = inspected[0];
        first.Width.ShouldBeGreaterThan(0);

        // Thumbnail
        var thumbResp = await _client.PostAsJsonAsync("/api/files/thumbnail", new { path = first.Path, size = 160 });
        thumbResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        thumbResp.Content.Headers.ContentType?.MediaType.ShouldBe("image/webp");
        (await thumbResp.Content.ReadAsByteArrayAsync()).Length.ShouldBeGreaterThan(0);

        // Live preview
        var previewResp = await _client.PostAsJsonAsync("/api/preview", new
        {
            path = first.Path,
            resize = new { width = 200, quality = 80, outputFormat = "webp" }
        });
        previewResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<PreviewResponseDto>(JsonOpts);
        preview.ShouldNotBeNull();
        preview.OutputWidth.ShouldBe(200);
        preview.DataUrl.ShouldStartWith("data:image/webp;base64,");
    }

    [Test]
    public async Task BatchJob_OverwriteAndUndo_RestoresExactOriginalBytes()
    {
        var p1 = Path.Combine(_imagesDir, "photo1.png");
        var originalBytes = await File.ReadAllBytesAsync(p1);

        var startResp = await _client.PostAsJsonAsync("/api/jobs", new BatchResizeRequest
        {
            InputPaths = [p1],
            OutputMode = BatchOutputMode.Overwrite,
            Resize = new ResizeOptions(Width: 160, OutputFormat: OutputFormat.KeepOriginal)
        }, JsonOpts);
        startResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var started = await startResp.Content.ReadFromJsonAsync<JobSnapshot>(JsonOpts);
        started.ShouldNotBeNull();

        // Wait for completion via polling/SSE.
        JobSnapshot? final = null;
        for (var i = 0; i < 60; i++)
        {
            final = await _client.GetFromJsonAsync<JobSnapshot>($"/api/jobs/{started.JobId}", JsonOpts);
            if (final?.Status is "completed" or "failed" or "cancelled")
                break;
            await Task.Delay(50);
        }

        final.ShouldNotBeNull();
        final.Status.ShouldBe("completed");
        final.Succeeded.ShouldBe(1);
        final.Summary.ShouldNotBeNull();
        final.Summary.CanUndo.ShouldBeTrue();

        using (var resizedBmp = SKBitmap.Decode(p1))
        {
            resizedBmp.Width.ShouldBe(160);
        }

        // Undo must restore the exact original 640x480 bytes!
        var undoResp = await _client.PostAsync($"/api/jobs/{started.JobId}/undo", content: null);
        undoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var undo = await undoResp.Content.ReadFromJsonAsync<UndoResult>(JsonOpts);
        undo.ShouldNotBeNull();
        undo.RestoredFiles.ShouldBe(1);

        var restoredBytes = await File.ReadAllBytesAsync(p1);
        restoredBytes.ShouldBe(originalBytes);
    }

    [Test]
    public async Task PresetsAndSettings_PersistAcrossRequests()
    {
        var presets = await _client.GetFromJsonAsync<List<ResizePreset>>("/api/presets", JsonOpts);
        presets.ShouldNotBeNull();
        presets.Count.ShouldBeGreaterThanOrEqualTo(5);

        // Upsert custom preset
        var custom = new ResizePreset
        {
            Id = "my-custom",
            Name = "My Custom",
            Description = "Custom 1000w webp",
            Resize = new ResizeOptions(Width: 1000, OutputFormat: OutputFormat.Webp, Quality: 80)
        };
        var putResp = await _client.PutAsJsonAsync("/api/presets/my-custom", custom, JsonOpts);
        putResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Delete custom succeeds; delete built-in rejected with 409
        (await _client.DeleteAsync("/api/presets/my-custom")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await _client.DeleteAsync("/api/presets/web-hero")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }
}
