#!/usr/bin/env bash
# Publishes the self-contained .NET 11 ir-sidecar single-file ReadyToRun binary into
# app/src-tauri/binaries/ir-sidecar-<triple> for Tauri bundling on macOS and Linux.
set -euo pipefail

fail() {
  echo "build-sidecar: $*" >&2
  exit 1
}

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
app_root="$(dirname "$here")"
repo_root="$(dirname "$app_root")"
project="$repo_root/src/ImageResize.Sidecar/ImageResize.Sidecar.csproj"
configuration=Release
target=""
ready_to_run=true

while [ $# -gt 0 ]; do
  case "$1" in
    --configuration | --target)
      [ $# -ge 2 ] || fail "$1 needs a value."
      case "$1" in
        --configuration) configuration="$2" ;;
        --target) target="$2" ;;
      esac
      shift 2
      ;;
    --configuration=*) configuration="${1#*=}"; shift ;;
    --target=*) target="${1#*=}"; shift ;;
    --no-ready-to-run) ready_to_run=false; shift ;;
    *) fail "unknown option '$1'." ;;
  esac
done

[ -f "$project" ] || fail "Sidecar project not found at $project."

if [ -z "$target" ]; then
  target="$(rustc -vV | sed -n 's/^host: //p')"
  [ -n "$target" ] || fail "Could not determine Rust host triple."
fi

case "$target" in
  x86_64-pc-windows-msvc) runtime=win-x64 ;;
  aarch64-pc-windows-msvc) runtime=win-arm64 ;;
  x86_64-apple-darwin) runtime=osx-x64 ;;
  aarch64-apple-darwin) runtime=osx-arm64 ;;
  x86_64-unknown-linux-gnu) runtime=linux-x64 ;;
  aarch64-unknown-linux-gnu) runtime=linux-arm64 ;;
  *) fail "Unsupported Rust target '$target'." ;;
esac

case "$target" in
  *-windows-*) ext=.exe ;;
  *) ext= ;;
esac

artifacts="$app_root/.sidecar-build"
echo "build-sidecar: publishing self-contained .NET 11 sidecar ($runtime, $configuration, ReadyToRun=$ready_to_run)"
dotnet publish "$project" \
  -c "$configuration" \
  -r "$runtime" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  "-p:CustomAfterMicrosoftCommonTargets=$here/sidecar-publish.targets" \
  -p:DebugType=none \
  "-p:PublishReadyToRun=$ready_to_run" \
  --artifacts-path "$artifacts" \
  --nologo || fail "dotnet publish failed."

pivot="$(printf '%s' "$configuration" | tr '[:upper:]' '[:lower:]')_$runtime"
published="$artifacts/publish/ImageResize.Sidecar/$pivot/ir-sidecar$ext"
[ -f "$published" ] || fail "Publish succeeded but binary missing at $published."

binaries="$app_root/src-tauri/binaries"
mkdir -p "$binaries"
dest="$binaries/ir-sidecar-$target$ext"
cp "$published" "$dest"
chmod +x "$dest"

echo "build-sidecar: ready at $dest (self-contained .NET 11)"
