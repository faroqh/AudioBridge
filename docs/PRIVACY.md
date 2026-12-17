# AudioBridge Privacy Statement

**Short version: AudioBridge never sends anything anywhere. No network access, no
accounts, no telemetry, no ads, no updates phoning home.**

## What the app does

- Receives Bluetooth A2DP audio from phones you pair (handled locally by the Windows
  Bluetooth stack and AudioBridge's in-process audio engine).
- Plays it mixed with your normal Windows audio on your selected output device.
- Stores your settings and logs **on this PC only**, in `%LocalAppData%\AudioBridge`:
  - `settings.json` — your preferences (volumes, device choice, reconnect options,
    theme, plus the ID/name of the last connected phone for auto-reconnect).
  - `logs\AudioBridge.log` — rotating local diagnostics (max ~10 MB), disableable in
    settings.
  - A per-user Run registry key **only if** you enable "Start with Windows".

## What the app does not do

- No internet communication of any kind (the app contains no networking code; it does
  not even open sockets).
- No telemetry, analytics, crash reporting or update checks.
- No cloud accounts, no sign-in, no user profiling.
- No audio recording to disk (audio passes through memory only; the probe's optional
  measurement statistics are peak/count numbers, never audio).
- No private audio transmission over the network (Bluetooth audio stays on the
  Bluetooth link between your phone and PC).

## Third-party code

The shipped app has **zero third-party runtime dependencies** (the audio layer uses
AudioBridge's own Core Audio COM interop). Build-time dependencies are limited to the
.NET SDK, xUnit (tests) and the WiX Toolset (installer).

## Diagnostics

"Copy diagnostics" places a local text report (status, settings, endpoint names, log
tail) on your clipboard. Nothing is transmitted; you decide what to do with it.

## Data retention

Settings and logs remain until you delete `%LocalAppData%\AudioBridge` or uninstall
and follow the complete-removal steps in docs/TROUBLESHOOTING.md.