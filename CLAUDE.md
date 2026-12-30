# CLAUDE.md

Guidance for coding agents and contributors working in this repository.

## Repository Architecture (v4.0 — Dual-Product Monorepo)

ImageResize ships **two integrated products** powered by one `.NET` imaging core:

1. **`.NET` NuGet Libraries (`net10.0;net11.0`):**
   - `src/ImageResize.Core` — Pure SkiaSharp 4.159 core library, resize math, EXIF orientation, watermarking, file cache, async batch engine, and undo manifests. Zero ASP.NET Core dependency.
   - `src/ImageResize.AspNetCore` — ASP.NET Core middleware (`PackageId=ImageResize`), OpenTelemetry `Meter` metrics, strict HTTP status codes, and `Accept: image/webp` content negotiation.
   - `src/ImageResize.Codecs.Magick` — Optional Apache 2.0 `Magick.NET-Q8-AnyCPU 15.1.2` codec adding animated GIF/WebP, HEIC/HEIF, AVIF, TIFF, SVG, CMYK→sRGB, and full EXIF/ICC metadata control.
2. **Cross-Platform Desktop App (Windows, macOS, Linux) + CLI (`ir`):**
   - `src/ImageResize.Cli` — Cross-platform CLI (`ir resize|probe|preset`).
   - `src/ImageResize.Sidecar` — Self-contained ReadyToRun `.NET 11` loopback HTTP + SSE engine (`ir-sidecar`).
   - `shell-ext/windows-explorer` — Native Rust Windows Explorer COM `IExplorerCommand` shell extension (`ir-shell-ext.dll`).
   - `app/src-tauri` — Tauri 2 Rust desktop shell (sidecar lifecycle, Windows Job Objects, single-instance handoff, OS integration, signed updater, NSIS hooks with legacy v1–v3 migration).
   - `app/src` — React 19 + TypeScript + Tailwind CSS v4 + Radix UI frontend.
   - `samples/ImageResize.Example` — ASP.NET Core Razor Pages demo (`net11.0`).
   - `tests/` — `ImageResize.Core.Tests`, `ImageResize.AspNetCore.Tests`, `ImageResize.Sidecar.Tests`.

## Key Commands

### `.NET` Solution (`ImageResize.slnx`)
```bash
dotnet build ImageResize.slnx -c Release
dotnet test ImageResize.slnx -c Release
dotnet pack src/ImageResize.Core/ImageResize.Core.csproj -c Release -o nupkgs
dotnet pack src/ImageResize.AspNetCore/ImageResize.AspNetCore.csproj -c Release -o nupkgs
dotnet pack src/ImageResize.Codecs.Magick/ImageResize.Codecs.Magick.csproj -c Release -o nupkgs
```

### Desktop App (`app/`)
```bash
cd app
npm install
npm run build:sidecar    # Publishes self-contained .NET 11 ir-sidecar (+ ir-shell-ext.dll on Windows)
npm run smoke:sidecar    # Verifies loopback auth, DNS rebinding guard, state lock, and zero-orphan exit
npm run format:check
npm run lint
npm run typecheck
npm test                 # Vitest unit tests
npm run build            # Vite production build
npm run e2e              # Playwright E2E + axe-core WCAG AA checks in Light & Dark themes
npx tauri build --bundles nsis   # Windows installer (or dmg / deb,appimage on macOS/Linux)
```

### Rust Verification
```bash
cd app/src-tauri && cargo clippy --all-targets -- -D warnings && cargo test
cd shell-ext/windows-explorer && cargo clippy --all-targets -- -D warnings
```

## Non-Negotiable Quality Rules
- `Directory.Build.props` enforces `TreatWarningsAsErrors=true` and `NuGetAuditLevel=low`. Never suppress warnings or commit vulnerable packages.
- All packages must remain strictly MIT / BSD / Apache 2.0 (never introduce AGPL/GPL/commercial codecs).
- All desktop installers MUST bundle `.NET 11` self-contained via `app/scripts/build-sidecar.*` so end-users require no `.NET` runtime.
- Keep `Version` in sync across `Directory.Build.props`, `app/package.json`, `app/src-tauri/tauri.conf.json`, and `app/src-tauri/Cargo.toml` before tagging `nuget-v*` or `app-v*`.
