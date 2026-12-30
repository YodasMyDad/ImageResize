using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImageResize.Codecs.Magick;
using ImageResize.Core.Batch;
using ImageResize.Core.Extensions;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using ImageResize.Core.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ImageResize.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static async Task<int> Main(string[] args)
    {
        var root = new RootCommand("ImageResize CLI (ir) — fast, cross-platform batch image resizer powered by SkiaSharp and Magick.NET.");
        root.Subcommands.Add(BuildResizeCommand());
        root.Subcommands.Add(BuildProbeCommand());
        root.Subcommands.Add(BuildPresetCommand());

        var parseResult = root.Parse(args);
        return await parseResult.InvokeAsync();
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddImageResizeCore();
        services.AddImageResizeMagickCodec(useComposite: true);
        return services.BuildServiceProvider();
    }

    private static Command BuildResizeCommand()
    {
        var inputsArg = new Argument<string[]>("inputs") { Description = "Image files or directories to resize.", Arity = ArgumentArity.OneOrMore };
        var widthOpt = new Option<int?>("--width", "-w") { Description = "Target width in pixels." };
        var heightOpt = new Option<int?>("--height", "-h") { Description = "Target height in pixels." };
        var percentOpt = new Option<int?>("--percent", "-p") { Description = "Scale percentage (e.g. 50)." };
        var maxMpOpt = new Option<double?>("--max-mp") { Description = "Maximum megapixel budget (e.g. 2.0)." };
        var qualityOpt = new Option<int?>("--quality", "-q") { Description = "Lossy encoder quality (1-100, default 82)." };
        var formatOpt = new Option<string?>("--format", "-f") { Description = "Output format: jpg, png, webp, avif, bmp, gif, tiff." };
        var modeOpt = new Option<string>("--mode", "-m") { Description = "Resize mode: fit, crop, pad, stretch.", DefaultValueFactory = _ => "fit" };
        var maxKbOpt = new Option<long?>("--max-kb") { Description = "Target maximum output file size in KB." };
        var outputOpt = new Option<string?>("--output", "-o") { Description = "Output directory (default: same folder as source)." };
        var templateOpt = new Option<string>("--template") { Description = "Filename template.", DefaultValueFactory = _ => "{name}-resized.{ext}" };
        var overwriteOpt = new Option<bool>("--overwrite") { Description = "Overwrite source files in place." };
        var allowUpscaleOpt = new Option<bool>("--allow-upscale") { Description = "Allow enlarging images beyond original dimensions." };
        var recursiveOpt = new Option<bool>("--recursive", "-r") { Description = "Include subdirectories when resizing folders.", DefaultValueFactory = _ => true };
        var skipLargerOpt = new Option<bool>("--skip-if-larger") { Description = "Skip writing output if larger than original." };
        var jsonOpt = new Option<bool>("--json") { Description = "Emit machine-readable JSON summary." };

        var cmd = new Command("resize", "Resize one or more images or folders.")
        {
            inputsArg, widthOpt, heightOpt, percentOpt, maxMpOpt, qualityOpt, formatOpt, modeOpt,
            maxKbOpt, outputOpt, templateOpt, overwriteOpt, allowUpscaleOpt, recursiveOpt, skipLargerOpt, jsonOpt
        };

        cmd.SetAction(async (parseResult, ct) =>
        {
            var inputs = parseResult.GetValue(inputsArg) ?? [];
            var formatStr = parseResult.GetValue(formatOpt);
            var outFormat = OutputFormat.KeepOriginal;
            if (!string.IsNullOrWhiteSpace(formatStr) && !FormatUtilities.TryParseOutputFormat(formatStr, out outFormat))
            {
                Console.Error.WriteLine($"Unknown format '{formatStr}'.");
                return 2;
            }

            var mode = parseResult.GetValue(modeOpt)?.ToLowerInvariant() switch
            {
                "crop" or "fill" => ResizeMode.FillCrop,
                "pad" or "contain" => ResizeMode.Pad,
                "stretch" => ResizeMode.Stretch,
                _ => ResizeMode.Fit
            };

            var outputDir = parseResult.GetValue(outputOpt);
            var overwrite = parseResult.GetValue(overwriteOpt);
            var outMode = overwrite
                ? BatchOutputMode.Overwrite
                : string.IsNullOrWhiteSpace(outputDir) ? BatchOutputMode.SameFolder : BatchOutputMode.CustomFolder;

            var maxKb = parseResult.GetValue(maxKbOpt);
            var request = new BatchResizeRequest
            {
                InputPaths = inputs,
                IncludeSubfolders = parseResult.GetValue(recursiveOpt),
                ScalePercent = parseResult.GetValue(percentOpt),
                MaxMegapixels = parseResult.GetValue(maxMpOpt),
                OutputMode = outMode,
                OutputFolder = outputDir,
                FilenameTemplate = parseResult.GetValue(templateOpt) ?? "{name}-resized.{ext}",
                SkipIfLarger = parseResult.GetValue(skipLargerOpt),
                Resize = new ResizeOptions(
                    Width: parseResult.GetValue(widthOpt),
                    Height: parseResult.GetValue(heightOpt),
                    Quality: parseResult.GetValue(qualityOpt),
                    Mode: mode,
                    OutputFormat: outFormat,
                    AllowUpscale: parseResult.GetValue(allowUpscaleOpt),
                    MaxOutputBytes: maxKb is > 0 ? maxKb.Value * 1024 : null)
            };

            await using var sp = BuildServices();
            var processor = sp.GetRequiredService<BatchImageProcessor>();
            var summary = await processor.ExecuteAsync(Guid.NewGuid().ToString("N")[..12], request, ct: ct);

            if (parseResult.GetValue(jsonOpt))
            {
                Console.WriteLine(JsonSerializer.Serialize(summary, JsonOpts));
            }
            else
            {
                Console.WriteLine(
                    $"Resized {summary.Succeeded}/{summary.Total} images ({summary.Skipped} skipped, {summary.Failed} failed) in {summary.ElapsedMs} ms — saved {ImageResult.FormatByteSize(summary.SavedBytes)} ({summary.SavedPercent:0.0}%).");
                foreach (var fail in summary.Outcomes.Where(o => !o.Succeeded))
                    Console.Error.WriteLine($"  FAILED {fail.SourcePath}: {fail.Error}");
            }

            return summary.Failed > 0 ? 1 : 0;
        });

        return cmd;
    }

    private static Command BuildProbeCommand()
    {
        var inputsArg = new Argument<string[]>("inputs") { Description = "Image files or directories to inspect.", Arity = ArgumentArity.OneOrMore };
        var jsonOpt = new Option<bool>("--json") { Description = "Emit JSON output." };

        var cmd = new Command("probe", "Inspect image dimensions, format, EXIF orientation, and alpha.")
        {
            inputsArg, jsonOpt
        };

        cmd.SetAction(async (parseResult, ct) =>
        {
            var inputs = parseResult.GetValue(inputsArg) ?? [];
            var files = BatchFileHelpers.DiscoverImages(inputs, includeSubfolders: true);
            await using var sp = BuildServices();
            var resizer = sp.GetRequiredService<IImageResizerService>();

            var results = new List<object>();
            foreach (var (file, _) in files)
            {
                await using var fs = File.OpenRead(file);
                var info = await resizer.ProbeAsync(fs, ct);
                var bytes = new FileInfo(file).Length;
                results.Add(new
                {
                    path = file,
                    fileSize = bytes,
                    width = info.Width,
                    height = info.Height,
                    rawWidth = info.RawWidth,
                    rawHeight = info.RawHeight,
                    exifOrientation = info.ExifOrientation,
                    format = info.Format,
                    contentType = info.ContentType,
                    hasAlpha = info.HasAlpha,
                    frameCount = info.FrameCount
                });

                if (!parseResult.GetValue(jsonOpt))
                {
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Path.GetFileName(file)}: {info.Width}x{info.Height} {info.Format} ({ImageResult.FormatByteSize(bytes)}, EXIF={info.ExifOrientation}, frames={info.FrameCount})"));
                }
            }

            if (parseResult.GetValue(jsonOpt))
                Console.WriteLine(JsonSerializer.Serialize(results, JsonOpts));

            return 0;
        });

        return cmd;
    }

    private static Command BuildPresetCommand()
    {
        var cmd = new Command("preset", "List or run built-in resize presets.");
        var listCmd = new Command("list", "List built-in presets.");
        listCmd.SetAction(_ =>
        {
            foreach (var p in BuiltInPresets.All)
                Console.WriteLine($"{p.Id,-18} {p.Name,-20} {p.Description}");
            return 0;
        });

        var idArg = new Argument<string>("presetId") { Description = "Preset id (run `ir preset list` to see ids)." };
        var inputsArg = new Argument<string[]>("inputs") { Description = "Files or directories to process.", Arity = ArgumentArity.OneOrMore };
        var outputOpt = new Option<string?>("--output", "-o") { Description = "Output directory." };
        var runCmd = new Command("run", "Run a built-in preset against input files or folders.")
        {
            idArg, inputsArg, outputOpt
        };
        runCmd.SetAction(async (parseResult, ct) =>
        {
            var id = parseResult.GetValue(idArg);
            var preset = BuiltInPresets.All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (preset is null)
            {
                Console.Error.WriteLine($"Unknown preset '{id}'. Run 'ir preset list' to view available presets.");
                return 2;
            }

            var outDir = parseResult.GetValue(outputOpt);
            var request = new BatchResizeRequest
            {
                InputPaths = parseResult.GetValue(inputsArg) ?? [],
                Resize = preset.Resize,
                ScalePercent = preset.ScalePercent,
                MaxMegapixels = preset.MaxMegapixels,
                ResponsiveWidths = preset.ResponsiveWidths,
                FilenameTemplate = preset.FilenameTemplate,
                OutputMode = string.IsNullOrWhiteSpace(outDir) ? BatchOutputMode.SameFolder : BatchOutputMode.CustomFolder,
                OutputFolder = outDir
            };

            await using var sp = BuildServices();
            var processor = sp.GetRequiredService<BatchImageProcessor>();
            var summary = await processor.ExecuteAsync(Guid.NewGuid().ToString("N")[..12], request, ct: ct);
            Console.WriteLine($"Preset '{preset.Name}': {summary.Succeeded}/{summary.Total} succeeded, saved {ImageResult.FormatByteSize(summary.SavedBytes)} ({summary.SavedPercent:0.0}%).");
            return summary.Failed > 0 ? 1 : 0;
        });

        cmd.Subcommands.Add(listCmd);
        cmd.Subcommands.Add(runCmd);
        return cmd;
    }
}
