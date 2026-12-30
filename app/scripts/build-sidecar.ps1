<#
.SYNOPSIS
Publishes the self-contained .NET 11 ir-sidecar single-file ReadyToRun binary (and on Windows, builds ir-shell-ext.dll)
into app/src-tauri/binaries/ for Tauri bundling. End-users require zero .NET runtime installed.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Target,
    [switch]$NoReadyToRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Fail([string]$Message) {
    [Console]::Error.WriteLine("build-sidecar: $Message")
    exit 1
}

$runtimes = @{
    'x86_64-pc-windows-msvc'    = 'win-x64'
    'aarch64-pc-windows-msvc'   = 'win-arm64'
    'x86_64-apple-darwin'       = 'osx-x64'
    'aarch64-apple-darwin'      = 'osx-arm64'
    'x86_64-unknown-linux-gnu'  = 'linux-x64'
    'aarch64-unknown-linux-gnu' = 'linux-arm64'
}

$appRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $appRoot
$project = Join-Path $repoRoot 'src\ImageResize.Sidecar\ImageResize.Sidecar.csproj'
if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    Fail "Sidecar project not found at $project."
}

if (-not $Target) {
    $rustc = Get-Command rustc -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if (-not $rustc) { Fail 'rustc not found on PATH.' }
    $hostLine = & $rustc -vV | Where-Object { $_ -like 'host: *' } | Select-Object -First 1
    $Target = $hostLine.Substring('host: '.Length).Trim()
}

$runtime = $runtimes[$Target]
if (-not $runtime) { Fail "Unsupported Rust target '$Target'." }
$extension = if ($Target -like '*-windows-*') { '.exe' } else { '' }

$artifacts = Join-Path $appRoot '.sidecar-build'
$r2r = if ($NoReadyToRun) { 'false' } else { 'true' }

Write-Host "build-sidecar: publishing self-contained .NET 11 sidecar ($runtime, $Configuration, ReadyToRun=$r2r)"
$publishArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-r', $runtime,
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    "-p:CustomAfterMicrosoftCommonTargets=$(Join-Path $PSScriptRoot 'sidecar-publish.targets')",
    '-p:DebugType=none',
    "-p:PublishReadyToRun=$r2r",
    '--artifacts-path', $artifacts,
    '--nologo'
)

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed with exit code $LASTEXITCODE." }

$published = Join-Path $artifacts "publish\ImageResize.Sidecar\$($Configuration.ToLowerInvariant())_$runtime\ir-sidecar$extension"
if (-not (Test-Path -LiteralPath $published -PathType Leaf)) {
    Fail "Publish succeeded but binary missing at $published."
}

$binaries = Join-Path $appRoot 'src-tauri\binaries'
New-Item -ItemType Directory -Force -Path $binaries | Out-Null
$dest = Join-Path $binaries "ir-sidecar-$Target$extension"
Copy-Item -LiteralPath $published -Destination $dest -Force

if ($extension -eq '.exe') {
    & node (Join-Path $PSScriptRoot 'sign.mjs') $dest
    if ($LASTEXITCODE -ne 0) { Fail 'Signing sidecar failed.' }

    # Also build & stage the native Rust Windows Explorer COM shell extension DLL.
    $shellExtDir = Join-Path $repoRoot 'shell-ext\windows-explorer'
    if (Test-Path -LiteralPath (Join-Path $shellExtDir 'Cargo.toml')) {
        Write-Host "build-sidecar: building Windows Explorer COM shell extension ($Target)"
        Push-Location $shellExtDir
        try {
            & cargo build --release --target $Target
            if ($LASTEXITCODE -ne 0) { Fail "cargo build for ir-shell-ext failed ($LASTEXITCODE)." }
            $dllSrc = Join-Path $shellExtDir "target\$Target\release\ir_shell_ext.dll"
            $dllDest = Join-Path $binaries 'ir-shell-ext.dll'
            Copy-Item -LiteralPath $dllSrc -Destination $dllDest -Force
            & node (Join-Path $PSScriptRoot 'sign.mjs') $dllDest
        } finally {
            Pop-Location
        }
    }
}

$mb = [math]::Round((Get-Item -LiteralPath $dest).Length / 1MB, 1)
Write-Host "build-sidecar: ready at $dest ($mb MB, self-contained .NET 11)"
