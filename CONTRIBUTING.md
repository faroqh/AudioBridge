# Contributing to AudioBridge

Thanks for helping improve AudioBridge! Bug reports, fixes, documentation and UI
improvements are welcome.

## Ground rules

- **Native Windows only** — C#/.NET 8 + WPF; no Electron, web views or browser UI.
- **No fake features** — do not add placeholder buttons, mock telemetry, or claims of
  functionality that is not implemented (for example AVRCP media transport, which has
  no public Windows API).
- **No network access, no telemetry, no third-party runtime dependencies.** The apps
  must keep working completely offline.
- Keep it accessible and honest: status text must reflect reality; unknown states stay
  unknown instead of pretending.

## Development setup

Requirements: Windows 10 2004+ / Windows 11 x64, .NET 8 SDK, PowerShell 5.1+.
Building the MSIs downloads the WiX 5 CLI locally into `build\tools\` (git-ignored).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 -Release
powershell -NoProfile -ExecutionPolicy Bypass -File build\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1   # both MSIs
```

Run the apps from source:

```powershell
dotnet run --project src\AudioBridge.Nova
dotnet run --project src\AudioBridge.App
```

## Pull requests

1. Keep changes focused and small; match the existing naming and style.
2. Add or update unit tests for engine/policy/settings changes (`tests/AudioBridge.Tests`).
3. Verify `dotnet build AudioBridge.sln -c Release` has **0 warnings / 0 errors** and
   all tests pass.
4. For UI changes, say which app and theme you tested (Nova Light/Dark/System, Classic)
   and include a screenshot if visual.
5. Note any hardware verification you did (Windows build, Bluetooth adapter, phone,
   output device) in the PR description.

## Reporting bugs

Open an issue with:
- Windows version and build (`winver`), app and version (**More → Copy diagnostics**
  for Nova; device dropdown → **Copy diagnostics** for Classic — review it for any
  personal info before posting).
- Bluetooth adapter / phone model / output device.
- What you expected vs what happened, and the relevant log lines from
  `%LocalAppData%\AudioBridgeNova\logs\AudioBridge.log` or
  `%LocalAppData%\AudioBridge\logs\AudioBridge.log`.

Please do not paste secrets, personal file paths or unrelated private data into issues.
