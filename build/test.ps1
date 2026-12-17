# build/test.ps1 - run the unit test suite (hardware tests are excluded by category).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File build\test.ps1
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

Push-Location $root
try {
    dotnet test tests\AudioBridge.Tests\AudioBridge.Tests.csproj --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
    Write-Host "Tests OK."
}
finally {
    Pop-Location
}