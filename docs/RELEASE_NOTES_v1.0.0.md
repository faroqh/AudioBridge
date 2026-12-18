# AudioBridge v1.0.0

Turn your Windows 10/11 PC into a Bluetooth speaker for your Android phone — no app on the phone, no drivers, no telemetry.

## Downloads

| File | What it is |
|---|---|
| **AudioBridgeNova-1.0.0-win-x64-Setup.msi** | **AudioBridge Nova** (recommended): redesigned one-screen console with Light/Dark themes, state-colored glowing status card and custom themed tray menu. |
| **AudioBridge-1.0.0-win-x64-Setup.msi** | **AudioBridge Classic**: compact translucent card UI with animated settings panel. |

Both are per-user installers — **no administrator rights required** — and can be installed side by side. Self-contained: no .NET runtime installation needed.

## Highlights

- **A2DP sink via the public Windows API** — pair your phone in Windows Bluetooth settings, select it in the app, and press play on the phone. Phone audio mixes with your PC's output through wired/USB headphones or speakers.
- **AudioBridge Nova**
  - Fixed-size 560×362 window that never resizes or reflows when status text changes.
  - Status card border shows bridge state: **glowing teal** when connected, **pulsing amber** while connecting, **grey** when idle/disabled, **rose** on give-up.
  - Phone selector, output selector, phone stream volume slider.
  - More menu: start with Windows, start minimized, auto-reconnect, notifications, logging, open Bluetooth settings, reset settings, copy diagnostics.
  - Light / Dark / System themes; custom themed tray menu (Open / Disable–Enable bridge / Reconnect / Exit).
  - Separate settings/logs (`%LocalAppData%\AudioBridgeNova`) and its own autostart entry.
- **Shared engine**: WASAPI capture → cubic resample → gain → anti-clipping limiter → selected output, automatic output fallback/restore, exponential-backoff reconnection with give-up + Retry, best-effort double-audio suppression, bounded rotating local logs.
- **34 unit tests passing**, zero third-party runtime dependencies, no network code.

## Requirements

- Windows 10 version 2004 (build 19041) or Windows 11, x64.
- Bluetooth adapter with A2DP sink support; phone paired in Windows.

## Notes

- **Unsigned installers:** Windows SmartScreen may warn on first run. Choose **More info → Run anyway** if you trust the source. (See `docs/SIGNING.md` to sign your own builds.)
- **If you see "Connected, but the audio sink endpoint did not appear":** start playback on the phone, then use **Reconnect** in the tray menu (or toggle the bridge switch off/on). Windows only exposes the A2DP capture endpoint while the phone is actually sending audio.
- Only one app can hold the phone's A2DP connection at a time if both Nova and Classic are installed.
- **SHA-256 checksums:**

```text
5902F788E6DDBFCBFF9D0FA15B84EA22A8493088EB098C311D84A7BEB384943B  AudioBridgeNova-1.0.0-win-x64-Setup.msi
6063392EAB9D2D60450A1173CD4F17A1E08DA35710B6DC62F1903E95BC43507A  AudioBridge-1.0.0-win-x64-Setup.msi
```

## Privacy

No network access, no accounts, no telemetry, no audio recording. Everything stays on your PC.

## License

MIT
