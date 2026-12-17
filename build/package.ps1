# build/package.ps1 - publish the self-contained app and build the per-user MSI.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1
# Output: artifacts\publish\ (app) and artifacts\AudioBridge-<ver>-x64-Setup.msi
[CmdletBinding()]
param(
    [string]$Version = "0.1.0",
    [string]$RuntimeIdentifier = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publishDir = Join-Path $root "artifacts\publish"
$artifacts = Join-Path $root "artifacts"

New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

# 1) Self-contained single-file publish (no .NET runtime required on the target PC).
dotnet publish (Join-Path $root "src\AudioBridge.App\AudioBridge.App.csproj") `
    -c Release `
    -r $RuntimeIdentifier `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# 2) WiX CLI (installed once, locally to build\tools).
$wix = Join-Path $root "build\tools\wix.exe"
if (-not (Test-Path $wix)) {
    dotnet tool install wix --tool-path (Join-Path $root "build\tools")
    if ($LASTEXITCODE -ne 0) { throw "WiX tool install failed." }
}

# 3) MSI.
$msi = Join-Path $artifacts "AudioBridge-$Version-$RuntimeIdentifier-Setup.msi"
$assetsDir = Join-Path $root "assets"
& $wix build (Join-Path $root "installer\AudioBridge.Setup\Product.wxs") `
    -d "PublishDir=$publishDir" `
    -d "AssetsDir=$assetsDir" `
    -o $msi
if ($LASTEXITCODE -ne 0) { throw "MSI build failed." }

Write-Host "Package OK: $msi"