# Changelog

All notable changes to **ImageResize** (both the `.NET` NuGet libraries and the Cross-Platform Desktop App & CLI) are documented here.

## [4.0.0] - 2026-12-30

### Highlights — Two Products, One Engine
- **Pure Cross-Platform `.NET` Libraries (`net10.0` + `net11.0`):**
  - New `ImageResize.Core` NuGet package with zero ASP.NET Core dependency — usable in Console apps, Worker Services, MAUI, Blazor, Azure Functions, and desktop apps.
  - Modernized `ImageResize` ASP.NET Core middleware package (backward-compatible PackageId) with OpenTelemetry `Meter` metrics, strict HTTP status semantics (`400`/`403`/`404`/`413`/`415`/`304`), `HEAD` support, optional `?mode=`, `?format=`, and `Accept: image/webp` content negotiation with `Vary: Accept`.
  - New optional `ImageResize.Codecs.Magick` NuGet package (`Magick.NET-Q8-AnyCPU 15.1.2`, Apache 2.0) adding animated GIF/WebP resizing, HEIC/HEIF, AVIF, TIFF, SVG, CMYK→sRGB conversion, and granular EXIF/IPTC/XMP/ICC `MetadataPolicy`.
  - Upgraded `SkiaSharp` to `4.159.0` (with `SkiaSharp.NativeAssets.Linux.NoDependencies 4.159.0`), `.NET 10` (`10.0.16`) & `.NET 11` (`11.0.1`), Central Package Management, `TreatWarningsAsErrors=true`, built-in SourceLink, and zero known NuGet advisories.
- **Enterprise Cross-Platform Desktop App (Windows, macOS, Linux) + CLI (`ir`):**
  - Rebuilt from scratch with **Tauri 2 (Rust) + React 19 + TypeScript + Tailwind CSS v4** backed by a **self-contained ReadyToRun `.NET 11` sidecar (`ir-sidecar`)** — end-users require **zero `.NET` runtime installed**.
  - Interactive split-screen before/after preview with live byte-size savings, zoom (`Fit`/`100%`/`200%`), checkerboard transparency, and EXIF auto-orientation badges.
  - Batch queue with Filmstrip / Grid / Table views, recursive folder scanning, clipboard screenshot paste (`Ctrl+V`), custom presets, 6 sizing modes (`Fit`, `Percent`, `Crop` with 9-point anchor, `Pad` with matte color, `Max KB` target-size binary search, `Max MP`), rotate/flip/sharpen, text & logo watermarks, responsive multi-width `srcset` export with `<picture>` HTML copy, pause/resume/cancel via SSE, background Watch Folders, and one-click **Undo Batch**.
  - **Native Windows Explorer COM `IExplorerCommand` shell extension (`ir-shell-ext.dll`)**: per-user `HKCU` registration handling 1 to 10,000+ selected Desktop, Explorer, and OneDrive files atomically without UAC prompts or `explorer.exe` restarts.
  - **Automatic Legacy v1–v3 Upgrade Migration:** Windows NSIS installer detects and cleanly removes legacy machine-wide Inno Setup installations (`{B8F3E9A1-7C2D-4F5E-9A3B-1E8D6C4A2F7B}_is1`) so right-click menus are never duplicated.
  - Native macOS Finder Quick Action (bundle-ID launcher, Apple Silicon + Intel DMGs) and Linux KDE Dolphin / GNOME Nautilus / Cinnamon Nemo integrations (`.deb` + `.AppImage`).
  - New `ir` command-line tool (`ir resize`, `ir probe`, `ir preset list|run`).

### Security & Reliability Fixes (Adversarial Audit)
- Fixed `WebRootPath` sibling-prefix path-traversal vulnerability (`StartsWith` without trailing directory separator).
- Fixed memory leak in `ConcurrentDictionary<string, SemaphoreSlim>` locking via reference-counted `AsyncKeyedLocker`.
- Fixed EXIF orientation rotation bugs (1–8) and alpha-channel flattening onto matte colors when converting PNG/WebP to JPEG/BMP.
- Fixed silent non-working PNG compression level and BMP encoding via `SKPixmap.Encode` and lossless BMP encoder.
- Fixed race condition in `FileSystemImageCache` temp filenames and added persisted `.meta` dimensions + throttled async size sweeper.
- Fixed `AddImageResize(WebApplicationBuilder)` configuration ordering bug.
- Fixed `ImageResizeMiddleware` HTTP `304 Not Modified` headers and removed invalid `Vary` response headers.

## [3.5.0] - Legacy Release
- Preserved on git tag `legacy-v3` (`439dc05`). See git history for v1–v3 changes.
