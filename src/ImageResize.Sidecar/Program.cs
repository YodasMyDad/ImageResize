using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImageMagick;
using ImageResize.Codecs.Magick;
using ImageResize.Core.Batch;
using ImageResize.Core.Extensions;
using ImageResize.Core.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Serilog;
using SkiaSharp;

namespace ImageResize.Sidecar;

internal sealed record SidecarCliOptions(
    string StateDir,
    int Port,
    bool StdinLifeline,
    bool DevMode);

internal sealed record InspectRequestDto(IReadOnlyList<string> Paths, bool IncludeSubfolders = true);
internal sealed record ThumbnailRequestDto(string Path, int Size = 240);
internal sealed record ClipboardImageRequestDto(string Base64Data, string? FileName = null);

public static class Program
{
    private const string TokenEnvVar = "IR_SIDECAR_TOKEN";
    private const string OriginsEnvVar = "IR_SIDECAR_ORIGINS";
    private const string ParentPidEnvVar = "IR_PARENT_PID";

    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("ir-sidecar [--state-dir <path>] [--port <n>] [--stdin-lifeline] [--dev]");
            return 0;
        }

        if (!TryParseArgs(args, out var cli, out var parseError))
        {
            await Console.Error.WriteLineAsync($"ir-sidecar: {parseError}");
            return 2;
        }

        var rawToken = Environment.GetEnvironmentVariable(TokenEnvVar);
        // Scrub token from process environment immediately so child processes never inherit it.
        Environment.SetEnvironmentVariable(TokenEnvVar, null);

        var generatedDevToken = false;
        string token;
        if (!string.IsNullOrEmpty(rawToken) && rawToken.Length >= 32)
        {
            token = rawToken;
        }
        else if (cli.DevMode)
        {
            token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            generatedDevToken = true;
        }
        else
        {
            await Console.Error.WriteLineAsync($"ir-sidecar: {TokenEnvVar} (>= 32 chars) is required unless --dev is set.");
            return 2;
        }

        // Acquire exclusive state-dir lock (matches ShoutingIguana exit code 3 when another sidecar holds it).
        Directory.CreateDirectory(cli.StateDir);
        FileStream stateLock;
        try
        {
            stateLock = new FileStream(
                Path.Combine(cli.StateDir, "sidecar.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException)
        {
            await Console.Error.WriteLineAsync($"ir-sidecar: another instance is already using state dir '{cli.StateDir}'.");
            return 3;
        }

        await using (stateLock)
        {
            var originsRaw = Environment.GetEnvironmentVariable(OriginsEnvVar) ?? string.Empty;
            var allowedOrigins = ParseAllowedOrigins(originsRaw, cli.DevMode);

            var logDir = Path.Combine(cli.StateDir, "logs");
            Directory.CreateDirectory(logDir);

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(
                    Path.Combine(logDir, "sidecar-.log"),
                    formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7)
                .CreateLogger();

            try
            {
                using var app = BuildApp(cli, token, allowedOrigins, out var boundPortAccessor);
                await app.StartAsync();

                var boundPort = boundPortAccessor();
                var appVersion = ReadVersion(typeof(Program).Assembly);

                // Emit exactly one JSON ready line to stdout (all logs go to stderr/file).
                var readyPayload = generatedDevToken
                    ? JsonSerializer.Serialize(new { @event = "ready", port = boundPort, version = appVersion, token })
                    : JsonSerializer.Serialize(new { @event = "ready", port = boundPort, version = appVersion });

                Console.Out.WriteLine(readyPayload);
                await Console.Out.FlushAsync();

                var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
                var jobManager = app.Services.GetRequiredService<JobManager>();

                using var monitorsCts = new CancellationTokenSource();
                lifetime.ApplicationStopping.Register(() =>
                {
                    jobManager.CancelAllActive();
                    monitorsCts.Cancel();
                });

                if (cli.StdinLifeline)
                    StartStdinLifeline(lifetime, monitorsCts.Token);

                if (int.TryParse(Environment.GetEnvironmentVariable(ParentPidEnvVar), out var parentPid) && parentPid > 0)
                    StartParentProcessWatcher(parentPid, lifetime, monitorsCts.Token);

                await app.WaitForShutdownAsync();
                return 0;
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"ir-sidecar: fatal error: {ex.Message}");
                Log.Fatal(ex, "Sidecar terminated with fatal error");
                return 1;
            }
            finally
            {
                await Log.CloseAndFlushAsync();
            }
        }
    }

    internal static WebApplication BuildApp(
        SidecarCliOptions cli,
        string token,
        IReadOnlySet<string> allowedOrigins,
        out Func<int> boundPortAccessor)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger, dispose: false);

        var boundPort = cli.Port;
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = 50 * 1024 * 1024; // Allow clipboard PNG/JPEG paste payloads.
            kestrel.Listen(IPAddress.Loopback, cli.Port);
        });

        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        builder.Services.AddImageResizeCore();
        builder.Services.AddImageResizeMagickCodec(useComposite: true);

        var stateStore = new SidecarStateStore(cli.StateDir);
        builder.Services.AddSingleton(stateStore);
        builder.Services.AddSingleton<JobManager>();
        builder.Services.AddSingleton<ImageInspectionAndPreviewService>();
        builder.Services.AddSingleton<WatchFolderService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WatchFolderService>());

        var app = builder.Build();

        int ResolveBoundPort()
        {
            if (boundPort > 0)
                return boundPort;

            var server = app.Services.GetRequiredService<IServer>();
            var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
            if (addresses is not null)
            {
                foreach (var addr in addresses)
                {
                    if (Uri.TryCreate(addr, UriKind.Absolute, out var uri) && uri.Port > 0)
                    {
                        boundPort = uri.Port;
                        break;
                    }
                }
            }

            return boundPort;
        }

        boundPortAccessor = ResolveBoundPort;

        app.UseMiddleware<SidecarSecurityMiddleware>(new SidecarSecurityConfig(token, allowedOrigins, ResolveBoundPort));
        MapEndpoints(app, stateStore);

        return app;
    }

    private static void MapEndpoints(WebApplication app, SidecarStateStore stateStore)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new
        {
            version = ReadVersion(typeof(Program).Assembly),
            coreVersion = ReadVersion(typeof(ImageResizerService).Assembly),
            skiaVersion = ReadVersion(typeof(SKBitmap).Assembly),
            magickVersion = ReadVersion(typeof(MagickImage).Assembly),
            runtime = RuntimeInformation.FrameworkDescription,
            pid = Environment.ProcessId,
            stateDir = stateStore.StateDir
        }));

        api.MapPost("/shutdown", (IHostApplicationLifetime lifetime, JobManager jobs) =>
        {
            jobs.CancelAllActive();
            _ = Task.Run(async () =>
            {
                await Task.Delay(50);
                lifetime.StopApplication();
            });
            return Results.Accepted();
        });

        api.MapPost("/files/inspect", async (InspectRequestDto req, ImageInspectionAndPreviewService inspector, CancellationToken ct) =>
        {
            if (req.Paths is null || req.Paths.Count == 0)
                return Results.Ok(Array.Empty<InspectedImageDto>());

            var inspected = await inspector.InspectAsync(req.Paths, req.IncludeSubfolders, ct);
            return Results.Ok(inspected);
        });

        api.MapPost("/files/clipboard", async (ClipboardImageRequestDto req, ImageInspectionAndPreviewService inspector, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Base64Data))
                return Results.BadRequest(new { type = "bad-request", title = "Clipboard image data is empty.", status = 400 });

            var payload = req.Base64Data;
            var commaIdx = payload.IndexOf(',', StringComparison.Ordinal);
            if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
                payload = payload[(commaIdx + 1)..];

            byte[] bytes;
            try { bytes = Convert.FromBase64String(payload); }
            catch (FormatException) { return Results.BadRequest(new { type = "bad-request", title = "Invalid base64 image payload.", status = 400 }); }

            var safeName = string.IsNullOrWhiteSpace(req.FileName)
                ? $"clipboard-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.png"
                : Path.GetFileName(req.FileName);

            var destPath = Path.Combine(stateStore.ClipboardDir, safeName);
            await File.WriteAllBytesAsync(destPath, bytes, ct);
            var inspected = await inspector.InspectSingleAsync(destPath, ct);
            return Results.Ok(inspected);
        });

        api.MapPost("/files/thumbnail", async (ThumbnailRequestDto req, ImageInspectionAndPreviewService inspector, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Path))
                return Results.BadRequest();

            try
            {
                var (bytes, ctType) = await inspector.GetThumbnailAsync(req.Path, req.Size, ct);
                return Results.File(bytes, ctType);
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound();
            }
        });

        api.MapPost("/files/original", async (ThumbnailRequestDto req, ImageInspectionAndPreviewService inspector, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Path))
                return Results.BadRequest();

            try
            {
                var (bytes, ctType) = await inspector.GetThumbnailAsync(req.Path, Math.Clamp(req.Size, 400, 1600), ct);
                return Results.File(bytes, ctType);
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound();
            }
        });

        api.MapPost("/preview", async (PreviewRequestDto req, ImageInspectionAndPreviewService inspector, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Path))
                return Results.BadRequest(new { type = "bad-request", title = "Image path is required.", status = 400 });

            try
            {
                var preview = await inspector.RenderPreviewAsync(req, ct);
                return Results.Ok(preview);
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound(new { type = "not-found", title = "Source image not found.", status = 404 });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.UnprocessableEntity(new { type = "preview-failed", title = ex.Message, status = 422 });
            }
        });

        api.MapPost("/jobs", (BatchResizeRequest req, JobManager jobs) =>
        {
            if (req.InputPaths is null || req.InputPaths.Count == 0)
                return Results.UnprocessableEntity(new { type = "invalid-options", title = "At least one image is required.", status = 422 });

            var snapshot = jobs.StartJob(req);
            return Results.Ok(snapshot);
        });

        api.MapGet("/jobs/{id}", (string id, JobManager jobs) =>
        {
            var snap = jobs.GetJob(id);
            return snap is null ? Results.NotFound() : Results.Ok(snap);
        });

        api.MapGet("/jobs/{id}/events", async (string id, JobManager jobs, HttpContext ctx) =>
        {
            var reader = jobs.Subscribe(id, out var sub);
            if (reader is null || sub is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            using (sub)
            {
                ctx.Response.Headers.ContentType = "text/event-stream";
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers["X-Accel-Buffering"] = "no";

                await foreach (var evt in reader.ReadAllAsync(ctx.RequestAborted))
                {
                    var json = JsonSerializer.Serialize(evt.Snapshot, SidecarStateStore.CompactJsonOpts);
                    await ctx.Response.WriteAsync($"event: {evt.Kind}\ndata: {json}\n\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
        });

        api.MapPost("/jobs/{id}/pause", (string id, JobManager jobs) =>
            jobs.PauseJob(id) ? Results.Ok(jobs.GetJob(id)) : Results.Conflict(new { type = "job-not-running", title = "Job cannot be paused.", status = 409 }));

        api.MapPost("/jobs/{id}/resume", (string id, JobManager jobs) =>
            jobs.ResumeJob(id) ? Results.Ok(jobs.GetJob(id)) : Results.Conflict(new { type = "job-not-paused", title = "Job is not paused.", status = 409 }));

        api.MapPost("/jobs/{id}/cancel", (string id, JobManager jobs) =>
            jobs.CancelJob(id) ? Results.Accepted() : Results.Conflict(new { type = "job-not-running", title = "Job is not running.", status = 409 }));

        api.MapPost("/jobs/{id}/undo", async (string id, JobManager jobs, CancellationToken ct) =>
        {
            var result = await jobs.UndoJobAsync(id, ct);
            return result is null
                ? Results.NotFound(new { type = "undo-unavailable", title = "No undo record available for this job.", status = 404 })
                : Results.Ok(result);
        });

        api.MapGet("/presets", () => Results.Ok(stateStore.GetPresets()));

        api.MapPut("/presets/{id}", (string id, ResizePreset preset) =>
        {
            var saved = stateStore.UpsertPreset(preset with { Id = id });
            return Results.Ok(saved);
        });

        api.MapDelete("/presets/{id}", (string id) =>
            stateStore.DeletePreset(id)
                ? Results.NoContent()
                : Results.Conflict(new { type = "cannot-delete", title = "Built-in presets cannot be deleted.", status = 409 }));

        api.MapGet("/settings", () => Results.Ok(stateStore.GetSettings()));

        api.MapPut("/settings", (SidecarSettings settings, WatchFolderService watchService) =>
        {
            var saved = stateStore.SaveSettings(settings);
            watchService.ReloadWatchers();
            return Results.Ok(saved);
        });
    }

    private static void StartStdinLifeline(IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var line = await Console.In.ReadLineAsync(ct);
                    if (line is null || line.Trim().Equals("shutdown", StringComparison.OrdinalIgnoreCase))
                    {
                        lifetime.StopApplication();
                        return;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException)
            {
                lifetime.StopApplication();
            }
        }, CancellationToken.None);
    }

    private static void StartParentProcessWatcher(int parentPid, IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var parent = Process.GetProcessById(parentPid);
                await parent.WaitForExitAsync(ct);
                lifetime.StopApplication();
            }
            catch (ArgumentException)
            {
                lifetime.StopApplication();
            }
            catch (InvalidOperationException)
            {
                lifetime.StopApplication();
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);
    }

    private static HashSet<string> ParseAllowedOrigins(string raw, bool devMode)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(entry);

        if (set.Count == 0 && devMode)
        {
            set.Add("http://localhost:51875");
            set.Add("http://127.0.0.1:51875");
            set.Add("http://tauri.localhost");
            set.Add("tauri://localhost");
        }

        return set;
    }

    private static bool TryParseArgs(string[] args, out SidecarCliOptions options, out string? error)
    {
        var stateDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ImageResize");
        var port = 0;
        var stdinLifeline = false;
        var devMode = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--state-dir" when i + 1 < args.Length:
                    stateDir = args[++i];
                    break;
                case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out var p) && p >= 0 && p <= 65535:
                    port = p;
                    i++;
                    break;
                case "--stdin-lifeline":
                    stdinLifeline = true;
                    break;
                case "--dev":
                    devMode = true;
                    break;
                default:
                    options = default!;
                    error = $"unknown or incomplete option '{args[i]}'.";
                    return false;
            }
        }

        options = new SidecarCliOptions(stateDir, port, stdinLifeline, devMode);
        error = null;
        return true;
    }

    private static string ReadVersion(Assembly asm)
    {
        var raw = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? asm.GetName().Version?.ToString()
            ?? "0.0.0";
        var plus = raw.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? raw[..plus] : raw;
    }
}
