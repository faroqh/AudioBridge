# build/build.ps1 - build the whole solution (Debug or Release).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 [-Release]
[CmdletBinding()]
param(
    [switch]$Release
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$configuration = if ($Release) { "Release" } else { "Debug" }

Push-Location $root
try {
    dotnet build AudioBridge.sln -c $configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed." }
    Write-Host "Build OK ($configuration)."
}
finally {
    Pop-Location
}