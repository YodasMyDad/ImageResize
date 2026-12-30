# ImageResize Sidecar API Reference (`ir-sidecar`)

`ir-sidecar` is a self-contained `.NET 11` minimal API executable bundled inside the Tauri 2 desktop application (`ImageResize`). It exposes a loopback-only HTTP + Server-Sent Events (SSE) API consumed by the React desktop UI.

## Startup & Lifecycle Contract

```bash
ir-sidecar [--state-dir <path>] [--port <0..65535>] [--stdin-lifeline] [--dev]
```

| Environment Variable | Required | Purpose |
| --- | --- | --- |
| `IR_SIDECAR_TOKEN` | Yes (unless `--dev`) | Random secret (`>= 32` chars). Scrubbed from process env immediately on startup. |
| `IR_SIDECAR_ORIGINS` | Recommended | Comma-separated allowlist of webview origins (e.g. `http://tauri.localhost`). |
| `IR_PARENT_PID` | Optional | PID of parent Tauri shell; sidecar shuts down cleanly if parent terminates. |
| `DOTNET_BUNDLE_EXTRACT_BASE_DIR` | Recommended | Per-version local data extraction directory for native SkiaSharp/Magick libs. |

### Handshake (stdout)

On successful startup, `ir-sidecar` writes **exactly one JSON line** to `stdout` (all logs go to `<state-dir>/logs/sidecar-*.log`):

```json
{"event":"ready","port":51234,"version":"4.0.0"}
```

### Exit Codes

| Code | Meaning |
| --- | --- |
| `0` | Clean shutdown (via `POST /api/shutdown`, `stdin` EOF / `shutdown`, or parent PID exit) |
| `1` | Unhandled fatal startup or runtime error |
| `2` | Invalid CLI arguments or missing `IR_SIDECAR_TOKEN` |
| `3` | Another `ir-sidecar` instance already holds `<state-dir>/sidecar.lock` |

## Security Model (`SidecarSecurityMiddleware`)

Every request under `/api/*` enforces all four checks before routing:

1. **Loopback binding:** Kestrel listens exclusively on `127.0.0.1`.
2. **DNS Rebinding protection:** `Host` header must match `127.0.0.1:<port>` or `localhost:<port>`, else `421 Misdirected Request`.
3. **Origin allowlist:** When `Origin` header is present, it must match `IR_SIDECAR_ORIGINS`, else `403 Forbidden`. Preflight `OPTIONS` requests from allowed origins return `204 No Content`.
4. **Constant-time Bearer token:** `Authorization: Bearer <token>` verified via `CryptographicOperations.FixedTimeEquals`, else `401 Unauthorized`. Tokens are **never** accepted in URL query strings.

## Endpoints

| Method | Path | Description |
| --- | --- | --- |
| `GET` | `/api/health` | Returns `version`, `coreVersion`, `skiaVersion`, `magickVersion`, `runtime`, `pid`, `stateDir`. |
| `POST` | `/api/shutdown` | Cancels active jobs and initiates clean graceful shutdown (`202 Accepted`). |
| `POST` | `/api/files/inspect` | Expands file & folder paths (optionally recursive) and probes dimensions, format, EXIF orientation, alpha, and frame count. |
| `POST` | `/api/files/clipboard` | Decodes base64 clipboard image into `<state-dir>/clipboard/` and returns `InspectedImageDto`. |
| `POST` | `/api/files/thumbnail` | Returns an EXIF-oriented WebP thumbnail (`image/webp`) cached in memory by `(path, mtime, size, maxDim)`. |
| `POST` | `/api/files/original` | Returns an EXIF-oriented display copy (`image/webp`, up to 1600px) for the Before pane in Split Preview. |
| `POST` | `/api/preview` | Runs the live resize pipeline on one image and returns `dataUrl`, exact `outputBytes`, `outputWidth`, `outputHeight`, `savedBytes`, `savedPercent`, and `elapsedMs`. |
| `POST` | `/api/jobs` | Starts an asynchronous batch resize job (`BatchResizeRequest`) and returns initial `JobSnapshot`. |
| `GET` | `/api/jobs/{id}` | Returns current `JobSnapshot` (including `BatchSummary` once finished). |
| `GET` | `/api/jobs/{id}/events` | Authenticated SSE (`text/event-stream`) emitting compact single-line JSON `JobSnapshot` frames (`snapshot`, `progress`, `paused`, `resumed`, `completed`, `cancelled`, `failed`). |
| `POST` | `/api/jobs/{id}/pause` | Pauses a running batch cleanly between files. |
| `POST` | `/api/jobs/{id}/resume` | Resumes a paused batch. |
| `POST` | `/api/jobs/{id}/cancel` | Cooperatively cancels an active batch. |
| `POST` | `/api/jobs/{id}/undo` | Restores pre-overwrite backups and deletes generated non-destructive files for that job (`UndoResult`). |
| `GET` | `/api/presets` | Lists built-in + user custom presets. |
| `PUT` | `/api/presets/{id}` | Creates or updates a user preset atomically in `presets.json`. |
| `DELETE` | `/api/presets/{id}` | Deletes a custom preset (`409 Conflict` for built-in presets). |
| `GET` | `/api/settings` | Reads persisted `settings.json` (theme, parallelism, watch folders, defaults). |
| `PUT` | `/api/settings` | Saves `settings.json` atomically and reloads background `WatchFolderService` watchers. |
