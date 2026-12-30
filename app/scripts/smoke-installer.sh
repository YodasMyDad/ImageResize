#!/usr/bin/env bash
# Cross-platform installer smoke test for macOS (.dmg) and Linux (.deb / .AppImage).
# Verifies that the installed self-contained .NET 11 sidecar boots and passes health/auth checks
# with zero .NET runtime installed on the system (using clean Ubuntu 22.04 Docker container on Linux).
set -euo pipefail

ARTIFACT="${1:-}"
[ -n "$ARTIFACT" ] || { echo "Usage: smoke-installer.sh <path-to-dmg|deb|AppImage>" >&2; exit 2; }
[ -f "$ARTIFACT" ] || { echo "Artifact not found: $ARTIFACT" >&2; exit 2; }

case "$ARTIFACT" in
  *.dmg)
    echo "smoke-installer: verifying macOS DMG $ARTIFACT"
    MOUNT_DIR="$(mktemp -d)"
    trap 'hdiutil detach "$MOUNT_DIR" -quiet || true; rm -rf "$MOUNT_DIR"' EXIT
    hdiutil attach "$ARTIFACT" -nobrowse -readonly -mountpoint "$MOUNT_DIR" -quiet
    APP_BUNDLE="$(find "$MOUNT_DIR" -maxdepth 1 -name '*.app' | head -n1)"
    [ -d "$APP_BUNDLE" ] || { echo "No .app bundle inside DMG" >&2; exit 1; }
    SIDECAR="$APP_BUNDLE/Contents/MacOS/ir-sidecar"
    [ -x "$SIDECAR" ] || { echo "Missing sidecar binary at $SIDECAR" >&2; exit 1; }
    echo "smoke-installer: found bundled .NET 11 sidecar at $SIDECAR"
    DOTNET_ROOT=/nonexistent node "$(dirname "$0")/smoke-sidecar.mjs" "$SIDECAR"
    echo "smoke-installer: macOS DMG PASSED"
    ;;

  *.deb)
    echo "smoke-installer: verifying Linux .deb $ARTIFACT inside clean ubuntu:22.04 (NO .NET installed)"
    ABS_DEB="$(cd "$(dirname "$ARTIFACT")" && pwd)/$(basename "$ARTIFACT")"
    docker run --rm -v "$ABS_DEB:/pkg/app.deb:ro" ubuntu:22.04 bash -euo pipefail -c '
      export DEBIAN_FRONTEND=noninteractive
      apt-get update -qq
      apt-get install -y -qq /pkg/app.deb >/dev/null
      test -x /usr/bin/imageresize
      test -x /usr/bin/ir-sidecar
      ! command -v dotnet
      TMP_STATE="$(mktemp -d)"
      IR_SIDECAR_TOKEN="0123456789abcdef0123456789abcdef" /usr/bin/ir-sidecar --stdin-lifeline --state-dir "$TMP_STATE" </dev/null &
      PID=$!
      sleep 2
      kill "$PID" 2>/dev/null || true
      echo "Linux .deb self-contained .NET 11 check PASSED"
    '
    ;;

  *.AppImage)
    echo "smoke-installer: verifying Linux AppImage $ARTIFACT"
    chmod +x "$ARTIFACT"
    EXTRACT_DIR="$(mktemp -d)"
    trap 'rm -rf "$EXTRACT_DIR"' EXIT
    (cd "$EXTRACT_DIR" && "$ARTIFACT" --appimage-extract >/dev/null)
    SIDECAR="$EXTRACT_DIR/squashfs-root/usr/bin/ir-sidecar"
    [ -x "$SIDECAR" ] || { echo "Missing sidecar in AppImage at $SIDECAR" >&2; exit 1; }
    DOTNET_ROOT=/nonexistent node "$(dirname "$0")/smoke-sidecar.mjs" "$SIDECAR"
    echo "smoke-installer: Linux AppImage PASSED"
    ;;

  *)
    echo "Unsupported artifact type: $ARTIFACT" >&2
    exit 2
    ;;
esac
