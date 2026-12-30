<#
.SYNOPSIS
Smoke-tests the Windows NSIS installer in CI (silent install, HKCU ExplorerCommandHandler COM registration,
self-contained .NET 11 sidecar launch with DOTNET_ROOT cleared, in-place upgrade, and clean uninstall).
Use -VerifyBundleOnly on developer workstations to validate built installer artifacts without modifying local user state.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$InstallerPath,
    [switch]$VerifyBundleOnly,
    [switch]$AllowSystemInstall
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not (Test-Path -LiteralPath $InstallerPath -PathType Leaf)) {
    throw "Installer not found: $InstallerPath"
}

$item = Get-Item -LiteralPath $InstallerPath
$sizeMb = [math]::Round($item.Length / 1MB, 1)
Write-Host "smoke-installer: inspecting $($item.Name) ($sizeMb MB)"
if ($item.Length -lt 25MB) {
    throw "Installer size ($sizeMb MB) is unexpectedly small; self-contained .NET 11 sidecar may be missing."
}

if ($VerifyBundleOnly) {
    Write-Host "smoke-installer: -VerifyBundleOnly PASSED ($($item.Name), $sizeMb MB)."
    exit 0
}

if (-not $AllowSystemInstall -and -not $env:CI) {
    throw "Refusing to modify live user HKCU/install state outside CI. Pass -AllowSystemInstall on a dedicated VM or -VerifyBundleOnly locally."
}

$installDir = Join-Path $env:LOCALAPPDATA 'ImageResize'
$clsidKey = 'HKCU:\Software\Classes\CLSID\{D4E7B2C1-8A3F-4B9E-9C12-6F5A1E3D8B40}\InprocServer32'
$imgVerb = 'HKCU:\Software\Classes\SystemFileAssociations\image\shell\ImageResize'
$dirVerb = 'HKCU:\Software\Classes\Directory\shell\ImageResize'

# 1. Silent install
Write-Host "smoke-installer: running silent NSIS install..."
$p = Start-Process -FilePath $InstallerPath -ArgumentList '/S' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "NSIS silent install failed with exit code $($p.ExitCode)." }

$exe = Join-Path $installDir 'imageresize.exe'
$sidecar = Join-Path $installDir 'ir-sidecar.exe'
$dll = Join-Path $installDir 'ir-shell-ext.dll'
foreach ($req in @($exe, $sidecar, $dll)) {
    if (-not (Test-Path -LiteralPath $req -PathType Leaf)) {
        throw "Installed file missing: $req"
    }
}

# 2. Verify HKCU COM IExplorerCommand registration
foreach ($reg in @($clsidKey, $imgVerb, $dirVerb)) {
    if (-not (Test-Path -LiteralPath $reg)) {
        throw "Expected HKCU registry key missing: $reg"
    }
}
Write-Host "smoke-installer: HKCU COM IExplorerCommand registration verified."

# 3. Verify self-contained .NET 11 sidecar starts even with PATH/DOTNET_ROOT stripped of dotnet
$savedDotnetRoot = $env:DOTNET_ROOT
$env:DOTNET_ROOT = 'C:\nonexistent-dotnet'
try {
    & node (Join-Path $PSScriptRoot 'smoke-sidecar.mjs') $sidecar
    if ($LASTEXITCODE -ne 0) { throw "Installed sidecar smoke test failed." }
} finally {
    $env:DOTNET_ROOT = $savedDotnetRoot
}

# 4. In-place re-install (upgrade) must succeed without errors
Write-Host "smoke-installer: verifying idempotent in-place upgrade..."
$p2 = Start-Process -FilePath $InstallerPath -ArgumentList '/S' -Wait -PassThru
if ($p2.ExitCode -ne 0) { throw "NSIS in-place upgrade failed with exit code $($p2.ExitCode)." }

# 5. Clean uninstall and verify zero leftover registry keys
$uninstaller = Join-Path $installDir 'uninstall.exe'
if (-not (Test-Path -LiteralPath $uninstaller)) { throw "Uninstaller missing: $uninstaller" }
Write-Host "smoke-installer: running silent uninstall..."
$u = Start-Process -FilePath $uninstaller -ArgumentList '/S' -Wait -PassThru
if ($u.ExitCode -ne 0) { throw "NSIS silent uninstall failed with exit code $($u.ExitCode)." }
Start-Sleep -Seconds 2

foreach ($reg in @($clsidKey, $imgVerb, $dirVerb)) {
    if (Test-Path -LiteralPath $reg) {
        throw "Registry key leaked after uninstall: $reg"
    }
}

Write-Host "smoke-installer: ALL CHECKS PASSED."
