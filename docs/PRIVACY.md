# AudioBridge Privacy Statement

**Short version: AudioBridge never sends anything anywhere. No network access, no
accounts, no telemetry, no ads, no update checks. This applies to both AudioBridge
Classic and AudioBridge Nova.**

## What the apps do

- Receive Bluetooth A2DP audio from phones you pair (handled locally by the Windows
  Bluetooth stack and AudioBridge's in-process audio engine).
- Play it mixed with your normal Windows audio on your selected output device.
- Store your settings and logs **on this PC only**:
  - AudioBridge Nova: `%LocalAppData%\AudioBridgeNova\`
  - AudioBridge Classic: `%LocalAppData%\AudioBridge\`
  - Each folder contains `settings.json` (your preferences: volumes, device choice,
    reconnect options, theme, and the ID/name of the last connected phone for
    auto-reconnect) and `logs\AudioBridge.log` (rotating local diagnostics, max ~10 MB,
    disableable in settings).
- Add a per-user Run registry key **only if** you enable "Start with Windows".

## What the apps do not do

- No internet communication of any kind (the apps contain no networking code; they do
  not even open sockets).
- No telemetry, analytics, crash reporting or update checks.
- No cloud accounts, no sign-in, no user profiling.
- No audio recording to disk (audio passes through memory only; the probe's optional
  measurement statistics are peak/count numbers, never audio).
- No audio transmission over the network (Bluetooth audio stays on the Bluetooth link
  between your phone and PC).

## Third-party code

The shipped apps have **zero third-party runtime dependencies** (the audio layer uses
AudioBridge's own Core Audio COM interop). Build-time dependencies are limited to the
.NET SDK, xUnit (tests) and the WiX Toolset (installer).

## Diagnostics

"Copy diagnostics" (Nova: **More → Copy diagnostics**; Classic: device dropdown context
menu) places a local text report (status, settings, endpoint names, log tail) on your
clipboard. Nothing is transmitted; you decide what to do with it.

## Data retention

Settings and logs remain until you delete the app's `%LocalAppData%` folder or uninstall
and follow the complete-removal steps in docs/TROUBLESHOOTING.md. Uninstalling the MSI
intentionally leaves settings and logs behind.
