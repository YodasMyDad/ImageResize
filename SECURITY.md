# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| 4.0.x (`.NET 10` / `.NET 11` & Cross-Platform Desktop App) | Yes |
| 3.x and earlier | End of life — please upgrade to 4.0 |

## Built-In Security Safeguards

### NuGet Libraries (`ImageResize.Core`, `ImageResize`, `ImageResize.Codecs.Magick`)
- **Path Traversal Protection:** Canonicalizes `WebRootPath` with trailing directory separator checks so sibling-prefix paths (e.g. `wwwroot2`) are rejected with `403 Forbidden`.
- **Decompression Bomb Defense:** Enforces configurable `MaxSourcePixels` (default `100,000,000` pixels) and `MaxSourceBytes` (default `50 MB`) before allocating full pixel buffers.
- **Strict Query & Method Enforcement:** ASP.NET Core middleware handles `GET` and `HEAD` only, validates integer dimensions against `MaxWidth` / `MaxHeight`, rejects unsupported formats (`415`) and oversize sources (`413`), and deduplicates concurrent cache-miss encodes via reference-counted per-key async locks (`AsyncKeyedLocker`).
- **Private Metadata Stripping:** Default `MetadataPolicy.StripPrivateKeepIcc` removes camera/GPS EXIF tags while preserving color profiles.

### Cross-Platform Desktop App (`imageresize` + `ir-sidecar`)
- **100% Local Processing:** Images never leave your computer. No telemetry, analytics, or cloud uploads.
- **Loopback Sidecar Isolation:** `ir-sidecar` binds exclusively to `127.0.0.1`, verifies `Host` headers (`421` against DNS rebinding), enforces strict `Origin` allowlists (`403`), and authenticates every call with a per-launch 64-hex random Bearer token verified in constant time (`CryptographicOperations.FixedTimeEquals`).
- **Zero-Orphan Process Lifecycle:** Enforced via `--stdin-lifeline`, parent PID watching, and Windows Job Objects (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`).
- **Signed In-App Updates:** Desktop auto-updates verify cryptographic Minisign signatures before installation.

## Reporting a Vulnerability

Please report security vulnerabilities privately via [GitHub Security Advisories](https://github.com/YodasMyDad/ImageResize/security/advisories/new) instead of opening a public issue. Include reproduction steps, affected version, and impact assessment.
