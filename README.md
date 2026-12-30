<div align="center">

<img src="https://raw.githubusercontent.com/YodasMyDad/ImageResize/master/assets/icon.png" alt="ImageResize" width="96" height="96" />

# ImageResize

**Two Products, One High-Performance Imaging Engine.**
Enterprise-grade **.NET 10 & .NET 11 NuGet Libraries** for dynamic image resizing **and** a **Cross-Platform Desktop App (Windows, macOS, Linux) + CLI** for instant on-the-fly batch resizing.

[![NuGet](https://img.shields.io/nuget/v/ImageResize?style=flat-square&logo=nuget&label=ImageResize&color=0273B3)](https://www.nuget.org/packages/ImageResize/)
[![Downloads](https://img.shields.io/nuget/dt/ImageResize?style=flat-square&logo=nuget&label=downloads&color=cc9900)](https://www.nuget.org/packages/ImageResize/)
[![NuGet Core](https://img.shields.io/nuget/v/ImageResize.Core?style=flat-square&logo=nuget&label=ImageResize.Core&color=0273B3)](https://www.nuget.org/packages/ImageResize.Core/)
[![Desktop Release](https://img.shields.io/github/v/release/YodasMyDad/ImageResize?style=flat-square&logo=github&label=Desktop%20App&color=2ea44f)](https://github.com/YodasMyDad/ImageResize/releases/latest)
[![.NET 10 & 11](https://img.shields.io/badge/.NET-10%20%7C%2011-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-MIT%20%2F%20Apache%202.0-blue?style=flat-square)](LICENSE)

[Desktop App Downloads](#desktop-app-windows-macos-linux) · [NuGet Packages](#net-nuget-packages) · [ASP.NET Core Quick Start](#aspnet-core-middleware-quick-start) · [Core Engine & CLI](#pure-net-library--cli) · [Upgrading from v1–v3](#upgrading-from-v1v3)

</div>

---

## Two Products in One Repository

| Product | Who It's For | What You Get |
| --- | --- | --- |
| **1. `.NET` NuGet Libraries** (`ImageResize`, `ImageResize.Core`, `ImageResize.Codecs.Magick`) | `.NET 10` & `.NET 11` developers building ASP.NET Core sites, APIs, worker services, MAUI apps, or Blazor apps | Drop-in ASP.NET Core URL resizing middleware (`?w=800&format=webp`), pure SkiaSharp 4 core engine, optional Magick.NET codec (HEIC/AVIF/animated GIF/EXIF/ICC), OpenTelemetry metrics, disk cache with thundering-herd protection |
| **2. Cross-Platform Desktop App & CLI** (`Windows`, `macOS`, `Linux`, `ir`) | Designers, developers, content teams, and power users resizing single or bulk images right from their desktop | Native Tauri 2 + React 19 UI backed by a **self-contained `.NET 11` engine** (**no `.NET` install required**), native Explorer/Finder/Linux right-click integration, live split-screen preview, custom presets, Watch Folders, and one-click Undo |

---

## Desktop App Preview

### Clean List-First Workspace (Light & Dark)

| Light Mode | Dark Mode |
| :---: | :---: |
| ![ImageResize Desktop — List View Light](https://raw.githubusercontent.com/YodasMyDad/ImageResize/master/docs/readme/01-hero-preview-light.png) | ![ImageResize Desktop — List View Dark](https://raw.githubusercontent.com/YodasMyDad/ImageResize/master/docs/readme/01-hero-preview-dark.png) |

### Interactive Split Preview & Instant Savings Dashboard

| Before / After Split Preview | Results Dashboard & One-Click Undo |
| :---: | :---: |
| ![ImageResize Desktop — Split Preview](https://raw.githubusercontent.com/YodasMyDad/ImageResize/master/docs/readme/02-batch-queue-light.png) | ![ImageResize Desktop — Results Dashboard](https://raw.githubusercontent.com/YodasMyDad/ImageResize/master/docs/readme/03-results-summary-dark.png) |

---

## Desktop App (Windows, macOS, Linux)

Download the latest installer from [**GitHub Releases**](https://github.com/YodasMyDad/ImageResize/releases/latest).
Every installer bundles a **self-contained ReadyToRun `.NET 11` imaging engine** — end-users **do not** need `.NET` installed.

| Platform | Installer | Native File-Manager Integration |
| --- | --- | --- |
| **Windows 10 / 11 (x64)** | `ImageResize_*_x64-setup.exe` (Per-user NSIS, no admin required) | Native Rust COM `IExplorerCommand` shell extension (`ir-shell-ext.dll`) — right-click 1 to 10,000+ Desktop, Explorer, or OneDrive images/folders atomically with zero `explorer.exe` restarts |
| **macOS Apple Silicon (M1–M4)** | `ImageResize_*_aarch64.dmg` | Drag to Applications + one-click Finder Quick Action (*Services → Resize Images*) using bundle-ID launch |
| **macOS Intel (x64)** | `ImageResize_*_x64.dmg` | Drag to Applications + one-click Finder Quick Action |
| **Linux (x64)** | `.deb` (Debian/Ubuntu) & `.AppImage` (Portable) | One-click KDE Dolphin ServiceMenu, GNOME Files (Nautilus) script, and Cinnamon Nemo action |

### Desktop Capabilities
- **Live Split-Screen Preview:** Interactive before/after wipe divider, `Fit / 100% / 200%` zoom, checkerboard transparency backdrop, real-time output byte size and `% saved`, plus EXIF orientation auto-fix indicators.
- **6 Precision Sizing Modes:** `Fit` (aspect-safe, never upscales unless explicitly enabled), `Percent`, `Crop` (with 9-point focal anchor grid), `Pad` (with matte color picker), `Max KB` (automatic quality binary search to hit upload limits), and `Max MP` (megapixel cap).
- **Bulk Performance:** Verified resizing **200 × 24 MP (`6016×4016`) DSLR JPEGs (271.8 MB) → 1280px WebP in 12.3 seconds** (`16.3 photos/sec`, saving **252.8 MB / 93.0%**).
- **Transforms, Watermarks & Metadata:** Rotate 90°/180°/270°, Flip H/V, post-downscale sharpen, text & PNG/WebP logo watermarks, CMYK/Display-P3 → sRGB conversion, and granular EXIF/GPS/ICC metadata control.
- **Developer & Content Superpowers:**
  - **Responsive Web Export (`srcset`):** Generate multiple widths (e.g. `400w, 800w, 1600w`) per image and copy ready-to-paste `<picture>` HTML.
  - **Watch Folders:** Automatically resize images dropped into configured drop folders using any preset.
  - **Clipboard Screenshot Paste (`Ctrl+V`):** Paste copied screenshots directly into the queue.
  - **One-Click Undo Batch:** Safely restores overwritten originals or removes generated files after any batch run.
  - **100% Offline & Private:** Zero cloud uploads, zero telemetry, zero ads.

### Upgrading from v1–v3
> **Existing Windows users (v1.x – v3.5):** Simply run the new v4.0 installer! It automatically detects legacy machine-wide Inno Setup installations (`C:\Program Files\ImageResize`, `HKLM`), cleanly removes old right-click entries so you never get duplicates, and installs the modern per-user v4.0 app with self-contained `.NET 11` and signed automatic updates. You can also verify or clean up legacy entries anytime inside **Settings → OS Integration**.

### First-Run Signing Notes (Unsigned Community Builds)
- **Windows SmartScreen:** Click *More info* → *Run anyway* until an EV/Trusted Signing certificate is configured.
- **macOS Gatekeeper:** Right-click `ImageResize.app` → *Open* (or run `xattr -dr com.apple.quarantine /Applications/ImageResize.app`).
- **Linux AppImage:** Make executable (`chmod +x ImageResize_*.AppImage`) and run.

---

## .NET NuGet Packages

All NuGet packages multi-target **`net10.0`** and **`net11.0`**, are 100% open-source (**MIT / Apache 2.0** — zero commercial licenses), include SourceLink + XML docs, and ship with zero known advisories.

| Package | NuGet | Downloads | Purpose |
| --- | :---: | :---: | --- |
| [**`ImageResize`**](https://www.nuget.org/packages/ImageResize/) | [![NuGet](https://img.shields.io/nuget/v/ImageResize?style=flat-square&logo=nuget&color=0273B3)](https://www.nuget.org/packages/ImageResize/) | [![Downloads](https://img.shields.io/nuget/dt/ImageResize?style=flat-square&logo=nuget&color=cc9900)](https://www.nuget.org/packages/ImageResize/) | ASP.NET Core dynamic image resizing middleware, DI extensions, and OpenTelemetry metrics |
| [**`ImageResize.Core`**](https://www.nuget.org/packages/ImageResize.Core/) | [![NuGet](https://img.shields.io/nuget/v/ImageResize.Core?style=flat-square&logo=nuget&color=0273B3)](https://www.nuget.org/packages/ImageResize.Core/) | [![Downloads](https://img.shields.io/nuget/dt/ImageResize.Core?style=flat-square&logo=nuget&color=cc9900)](https://www.nuget.org/packages/ImageResize.Core/) | Pure SkiaSharp 4.159 imaging engine, EXIF auto-orient, watermarks, disk cache, and batch processor (zero ASP.NET dependency) |
| [**`ImageResize.Codecs.Magick`**](https://www.nuget.org/packages/ImageResize.Codecs.Magick/) | [![NuGet](https://img.shields.io/nuget/v/ImageResize.Codecs.Magick?style=flat-square&logo=nuget&color=0273B3)](https://www.nuget.org/packages/ImageResize.Codecs.Magick/) | [![Downloads](https://img.shields.io/nuget/dt/ImageResize.Codecs.Magick?style=flat-square&logo=nuget&color=cc9900)](https://www.nuget.org/packages/ImageResize.Codecs.Magick/) | Optional Apache 2.0 Magick.NET 15 codec adding animated GIF/WebP, HEIC/HEIF, AVIF, TIFF, SVG, CMYK→sRGB, and full EXIF/ICC control |

---

## ASP.NET Core Middleware Quick Start

```bash
dotnet add package ImageResize
# Optional: add HEIC, AVIF, animated GIF/WebP, TIFF, SVG & EXIF/ICC preservation
dotnet add package ImageResize.Codecs.Magick
```

```csharp
using ImageResize.AspNetCore.Extensions;
using ImageResize.Codecs.Magick;

var builder = WebApplication.CreateBuilder(args);

builder.AddImageResize(options =>
{
    options.DefaultQuality = 82;
    options.MaxWidth = 3840;
    options.MaxHeight = 2160;
    options.AllowFormatQuery = true;       // enables ?format=webp|avif|jpeg|png
    options.AllowModeQuery = true;         // enables ?mode=fit|crop|pad
    options.AutoNegotiateWebP = true;      // serves WebP automatically when Accept includes image/webp
});

// Optional: register Magick.NET composite codec (SkiaSharp fast path + Magick fallback)
builder.Services.AddImageResizeMagickCodec();

var app = builder.Build();

app.UseImageResize();
app.UseStaticFiles();
app.Run();
```

### Request URL Examples

```html
<!-- Proportional fit (max 800px wide, never upscales by default) -->
<img src="/images/hero.jpg?w=800" />

<!-- Exact square center crop converted to WebP at quality 80 -->
<img src="/images/avatar.jpg?w=400&h=400&mode=crop&format=webp&q=80" />

<!-- Pad to exact box with white matte -->
<img src="/images/logo.png?w=600&h=400&mode=pad&bg=FFFFFF" />
```

### Strict HTTP Semantics & Hardening
- Handles `GET` and `HEAD` only (other methods pass through).
- Canonicalizes `WebRootPath` with trailing directory-separator checks (`403 Forbidden` on traversal).
- Validates dimensions & formats (`400 Bad Request`, `413 Payload Too Large` on pixel/byte bombs, `415 Unsupported Media Type`).
- RFC-compliant `ETag` + `If-None-Match` (`304 Not Modified` preserves `ETag`, `Cache-Control`, and `Vary`).
- Reference-counted `AsyncKeyedLocker` deduplicates concurrent cold-cache requests with zero memory leak.
- OpenTelemetry `Meter` (`ImageResize`) tracks `imageresize.requests`, `imageresize.cache.hits`, `imageresize.cache.misses`, `imageresize.errors`, and `imageresize.resize.duration`.

---

## Pure .NET Library & CLI

### Using `ImageResize.Core` Outside ASP.NET Core

```csharp
using ImageResize.Core.Extensions;
using ImageResize.Core.Interfaces;
using ImageResize.Core.Models;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddImageResizeCore();
using var provider = services.BuildServiceProvider();

var resizer = provider.GetRequiredService<IImageResizerService>();
await using var input = File.OpenRead("photo.jpg");

using var result = await resizer.ResizeAsync(
    input,
    "image/jpeg",
    new ResizeOptions(
        Width: 1600,
        Quality: 82,
        OutputFormat: OutputFormat.Webp,
        AutoOrient: true,
        MetadataPolicy: MetadataPolicy.StripPrivateKeepIcc));

await using var output = File.Create("photo-1600w.webp");
await result.Stream.CopyToAsync(output);
```

### Cross-Platform CLI (`ir`)

```bash
# Resize an entire folder recursively to 1280px WebP
ir resize ./photos --width 1280 --format webp --quality 82 --output ./web

# Hit an exact byte budget (< 300 KB) for upload limits
ir resize ./banners --width 1920 --max-size-kb 300 --format jpeg

# Inspect dimensions, EXIF orientation, alpha, and frame count as JSON
ir probe ./photo.jpg --json

# List or run built-in presets
ir preset list
ir preset run web-hero ./photos
```

---

## Format & Codec Support Matrix

| Format | `ImageResize.Core` (SkiaSharp 4.159) | + `ImageResize.Codecs.Magick` (Magick.NET 15) | Desktop App |
| --- | :---: | :---: | :---: |
| **JPEG** (with EXIF auto-orient 1–8) | Read & Write | Read & Write | Read & Write |
| **PNG** (alpha + zlib level 0–9) | Read & Write | Read & Write | Read & Write |
| **WebP** (lossy & lossless) | Read & Write | Read & Write (+ Animated) | Read & Write (+ Animated) |
| **BMP** | Read & Write | Read & Write | Read & Write |
| **GIF** | Static Read | Animated Read & Write | Animated Read & Write |
| **AVIF** | — | Read & Write | Read & Write |
| **HEIC / HEIF** (iPhone photos) | — | Read | Read |
| **TIFF** | — | Read & Write | Read & Write |
| **SVG** | — | Rasterize Read | Rasterize Read |
| **EXIF / IPTC / XMP / ICC Control** | Auto-orient + Strip | Strip Private / Keep ICC / Preserve All / Strip All | Full Policy Support |
| **CMYK → sRGB Conversion** | — | Yes | Yes |

---

## Building from Source

Prerequisites: `.NET 10` & `.NET 11` SDKs, Node.js `24+`, Rust `1.90+`.

```bash
# 1. Build & test all .NET libraries, CLI, sidecar, and test suites
dotnet build ImageResize.slnx -c Release
dotnet test ImageResize.slnx -c Release

# 2. Build self-contained .NET 11 sidecar & run desktop app checks
cd app
npm install
npm run build:sidecar
npm run smoke:sidecar
npm run lint && npm run typecheck && npm test && npm run e2e

# 3. Package native desktop installer for your OS
npx tauri build
```

See [docs/sidecar-api.md](docs/sidecar-api.md), [CHANGELOG.md](CHANGELOG.md), and [SECURITY.md](SECURITY.md) for architecture and security details.

---

## License

Licensed under the [MIT License](LICENSE). Optional `ImageResize.Codecs.Magick` integrates `Magick.NET` (Apache 2.0).
