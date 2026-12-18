# build/package.ps1 - publish AudioBridge Nova as a self-contained single-file app and
# build the per-user Inno Setup installer.
#
# Requirements: .NET 8 SDK and Inno Setup 6 (ISCC.exe).
#   winget install JRSoftware.InnoSetup
#   or: choco install innosetup
#
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1 -Version 1.0.0
# Output:
#   artifacts\AudioBridgeNova-<ver>-win-x64-Setup.exe
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$RuntimeIdentifier = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root "artifacts"
$publishDir = Join-Path $artifacts "publish\AudioBridgeNova"
$iss = Join-Path $root "installer\AudioBridgeNova.Setup\AudioBridgeNova.iss"

function Find-Iscc {
    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    throw "Inno Setup 6 (ISCC.exe) was not found. Install it with 'winget install JRSoftware.InnoSetup' or 'choco install innosetup'."
}

New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

# A running copy locks the exe; close it before publishing.
Get-Process -Name AudioBridgeNova -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

dotnet publish (Join-Path $root "src\AudioBridge.Nova\AudioBridge.Nova.csproj") `
    -c Release `
    -r $RuntimeIdentifier `
    --self-contained true `
    -p:Version=$Version `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:SatelliteResourceLanguages=en `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "Publish failed for AudioBridge Nova." }

$iscc = Find-Iscc
& $iscc "/Q" "/DAppVersion=$Version" $iss
if ($LASTEXITCODE -ne 0) { throw "Installer build failed for AudioBridge Nova." }

$installer = Join-Path $artifacts "AudioBridgeNova-$Version-$RuntimeIdentifier-Setup.exe"
if (-not (Test-Path $installer)) { throw "Expected installer was not created: $installer" }
$size = [math]::Round((Get-Item $installer).Length / 1MB, 1)
Write-Host "Package OK (AudioBridge Nova): $installer ($size MB)"
