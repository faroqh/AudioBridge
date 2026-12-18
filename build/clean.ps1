# build/clean.ps1 - remove build outputs and artifacts.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build\clean.ps1
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

Push-Location $root
try {
    dotnet clean AudioBridge.sln --nologo | Out-Null

    Get-ChildItem -Path $root -Recurse -Directory -Include bin, obj |
        Where-Object { $_.FullName -notmatch '\\AI_UI\\node_modules\\' } |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

    $artifacts = Join-Path $root "artifacts"
    if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }

    Write-Host "Clean OK."
}
finally {
    Pop-Location
}
