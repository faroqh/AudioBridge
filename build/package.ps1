# build/package.ps1 - publish self-contained single-file apps and build the per-user MSIs.
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1 -Target Nova
# Output:
#   artifacts\AudioBridge-<ver>-win-x64-Setup.msi
#   artifacts\AudioBridgeNova-<ver>-win-x64-Setup.msi
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$RuntimeIdentifier = "win-x64",
    [ValidateSet("All", "Nova", "Main")]
    [string]$Target = "All"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root "artifacts"
$assetsDir = Join-Path $root "assets"

New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

function Publish-App {
    param([string]$Project, [string]$OutDir, [string]$Label)

    if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

    dotnet publish $Project `
        -c Release `
        -r $RuntimeIdentifier `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:SatelliteResourceLanguages=en `
        -o $OutDir
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $Label." }
}

function Build-Msi {
    param([string]$Wxs, [string]$PublishDir, [string]$MsiPath, [string]$Label)

    & $script:wix build $Wxs `
        -d "PublishDir=$PublishDir" `
        -d "AssetsDir=$assetsDir" `
        -o $MsiPath
    if ($LASTEXITCODE -ne 0) { throw "MSI build failed for $Label." }
    $size = [math]::Round((Get-Item $MsiPath).Length / 1MB, 1)
    Write-Host "Package OK ($Label): $MsiPath ($size MB)"
}

# WiX CLI (installed once, locally to build\tools).
$script:wix = Join-Path $root "build\tools\wix.exe"
if (($Target -eq "All" -or $Target -eq "Nova" -or $Target -eq "Main") -and -not (Test-Path $script:wix)) {
    dotnet tool install wix --tool-path (Join-Path $root "build\tools")
    if ($LASTEXITCODE -ne 0) { throw "WiX tool install failed." }
}

if ($Target -eq "All" -or $Target -eq "Nova") {
    $novaPublish = Join-Path $artifacts "publish\AudioBridgeNova"
    Publish-App (Join-Path $root "src\AudioBridge.Nova\AudioBridge.Nova.csproj") $novaPublish "AudioBridge Nova"
    $novaMsi = Join-Path $artifacts "AudioBridgeNova-$Version-$RuntimeIdentifier-Setup.msi"
    Build-Msi (Join-Path $root "installer\AudioBridgeNova.Setup\Product.wxs") $novaPublish $novaMsi "AudioBridge Nova"
}

if ($Target -eq "All" -or $Target -eq "Main") {
    $mainPublish = Join-Path $artifacts "publish\AudioBridge"
    Publish-App (Join-Path $root "src\AudioBridge.App\AudioBridge.App.csproj") $mainPublish "AudioBridge"
    $mainMsi = Join-Path $artifacts "AudioBridge-$Version-$RuntimeIdentifier-Setup.msi"
    Build-Msi (Join-Path $root "installer\AudioBridge.Setup\Product.wxs") $mainPublish $mainMsi "AudioBridge"
}
