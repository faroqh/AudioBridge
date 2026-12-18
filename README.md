# AudioBridge

**Turn your Windows PC into a Bluetooth speaker for your Android phone — no app on the phone, no drivers, no telemetry.**

AudioBridge makes your PC advertise itself as a Bluetooth A2DP **sink** using the public Windows API (`Windows.Media.Audio.AudioPlaybackConnection`, Windows 10 2004+). Pair your phone in Windows, press play in any phone app, and the audio is captured, mixed and played through your PC's wired or USB headphones/speakers together with your normal Windows audio.

Two native WPF interfaces ship side by side:

| AudioBridge Nova (recommended) | AudioBridge Classic |
|---|---|
| One-screen fixed-size console, painted aurora theme (Light / Dark / System), state-colored glowing status card, custom themed tray menu. | Compact translucent card with in-window settings view and native tray menu. |

<p align="center">
  <img src="docs/screenshots/nova-dark.png" alt="AudioBridge Nova — dark theme" width="49%" />
  <img src="docs/screenshots/nova-light.png" alt="AudioBridge Nova — light theme" width="49%" />
</p>

## Download & install

1. Go to the **[Releases](../../releases/latest)** page.
2. Download the installer you want:
   - **`AudioBridgeNova-1.0.0-win-x64-Setup.msi`** — AudioBridge Nova (recommended)
   - **`AudioBridge-1.0.0-win-x64-Setup.msi`** — AudioBridge Classic
3. Run the MSI. Installation is **per-user** (`%LocalAppData%`) and needs **no administrator rights**.
4. Launch **AudioBridge Nova** from the Start Menu.

> **Note:** the installers are not code-signed, so Windows SmartScreen may show a "Windows protected your PC" prompt. Choose **More info → Run anyway** if you trust the source. See [docs/SIGNING.md](docs/SIGNING.md) if you want to sign your own builds.

Both apps can be installed together: each has its own executable, Start Menu shortcut, settings folder and tray icon. Only one app can hold the phone's A2DP connection at a time.

### Uninstall

**Settings → Apps → Installed apps → AudioBridge Nova (or AudioBridge) → Uninstall** (or `msiexec /x {product-code}`). Settings and logs in `%LocalAppData%\AudioBridgeNova` / `%LocalAppData%\AudioBridge` are kept on purpose; delete that folder for a complete removal. Full steps are in [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

## Quick start

1. **Pair your phone** in Windows: *Settings → Bluetooth & devices → Add device → Bluetooth*. AudioBridge can open this page from its menu.
2. Open **AudioBridge Nova** and make sure the bridge switch is on.
3. Pick your phone from the **PHONE** field (selecting a phone connects it).
4. Pick where sound should come out in **OUTPUT** (or leave *System default*).
5. **Play audio on the phone.** Windows exposes the A2DP capture endpoint only while the phone is actually sending audio — if the first connect happens before playback, start a song and press **Reconnect** in the tray menu.
6. Adjust the **phone volume** slider to change the bridged stream level. Windows system sounds mix in automatically.

The window can be closed to the tray; the bridge keeps running. Right-click the tray icon for **Open / Disable bridge / Reconnect / Exit**.

## Features

### AudioBridge Nova
- Fixed **560 × 362** one-screen console — no layout jumping when status messages appear (space is reserved).
- Status card border doubles as the indicator: **glowing teal** when connected, **pulsing amber** while connecting/backing off, **grey** when idle/disabled, **rose** when retries gave up.
- Phone selector, playback output selector, and one volume slider (phone stream).
- **More** menu: Start with Windows, Start minimized, Auto-reconnect, Notifications, Logging, Open Bluetooth settings, Reset settings, Copy diagnostics.
- Light / Dark / System themes, applied instantly and persisted.
- Custom themed tray menu drawn by the app (not the native Win32 popup), DPI-aware.
- Own identity: `AudioBridgeNova.exe`, separate settings/logs (`%LocalAppData%\AudioBridgeNova`), so it coexists with Classic.

### AudioBridge Classic
- Translucent acrylic card UI with animated in-window settings panel.
- Grouped device selector with disconnect, device context actions (Forget device / Copy diagnostics / Reset settings).
- Native tray menu and balloon notifications.

### Shared engine
- **A2DP sink** via the public Windows API — no companion app on the phone, no virtual driver, no code signing.
- **WASAPI audio pipeline**: capture → resample (44.1/48 kHz and any pair) → Android gain → master gain → anti-clipping limiter → shared-mode render to the chosen output.
- **Output fallback**: if the selected output disappears, audio falls back to the system default with one notification and optional automatic restore.
- **Automatic reconnection** with exponential backoff (5 → 10 → 20 → 40 → 60 s cap), give-up after 5 consecutive failures with a manual **Retry**, and reconnect after sleep/resume or adapter restarts. Manual disconnect and a disabled Bluetooth radio are respected.
- **Best-effort double-audio suppression** (mutes Windows' own A2DP playback session, never user apps).
- Bounded rotating local logs (~10 MB cap, can be disabled), one-click diagnostics copy, optional start with Windows, start minimized.
- **Zero third-party runtime dependencies**, self-contained single-file executable (~69 MB; no .NET runtime installation needed).

## Known limitations (please read)

- **Unsigned installers** may trigger SmartScreen on first download.
- **Windows volume is device-wide.** Per-source gain for other Windows apps would require a signed virtual audio driver, which is intentionally not included.
- **No media transport buttons.** Previous/Play/Pause/Next over AVRCP has no public Windows API; the buttons were removed rather than shipping non-functional stubs.
- **Phone audio must be playing** for Windows to expose the A2DP capture endpoint. If you see *"Connected, but the audio sink endpoint did not appear"*, start playback on the phone and use **Reconnect** (or toggle the bridge off/on).
- **Bluetooth adapter support varies.** A2DP sink support depends on the adapter/driver stack; unknown vendor stacks may fail at `OpenAsync` (see [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md)).
- **Phone volume slider** is a software gain on the bridged stream; the phone's own media volume still applies, exactly like a Bluetooth speaker.
- **Codec (SBC/AAC/aptX)** is chosen by Windows, your adapter and the phone.
- **Discoverability is controlled by Windows.** The app opens the Windows Bluetooth settings page for pairing.
- **Tested environment:** Windows 11 x64 with a Redmi Note 8 Pro; connection, UI, installer and unit tests were verified there. Other hardware combinations are tracked in [docs/TESTING.md](docs/TESTING.md).

## Privacy

**No network access, no telemetry, no accounts, no audio recording.** Everything stays on your PC. Settings and logs live in `%LocalAppData%\AudioBridgeNova` (Nova) or `%LocalAppData%\AudioBridge` (Classic). Read [docs/PRIVACY.md](docs/PRIVACY.md).

## Requirements

- Windows 10 version 2004 (build 19041) or Windows 11, x64.
- A Bluetooth adapter with A2DP sink support.
- An Android phone (or any A2DP source) paired in Windows.
- No .NET runtime needed for the installed app. Building from source requires the .NET 8 SDK; packaging downloads WiX 5 locally.

## Build, test, package

```powershell
# build everything (Debug / Release)
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 -Release

# run the 34 unit tests
powershell -NoProfile -ExecutionPolicy Bypass -File build\test.ps1

# run from source
dotnet run --project src\AudioBridge.Nova
dotnet run --project src\AudioBridge.App

# hardware/diagnostic probe (lists devices, opens the A2DP sink, measures capture)
dotnet run --project src\AudioBridge.Probe

# publish self-contained apps and build both MSIs (into artifacts\)
powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1 -Target Nova

# clean outputs
powershell -NoProfile -ExecutionPolicy Bypass -File build\clean.ps1
```

Packaging output:
- `artifacts\AudioBridgeNova-1.0.0-win-x64-Setup.msi`
- `artifacts\AudioBridge-1.0.0-win-x64-Setup.msi`

## Repository layout

```
src/AudioBridge.Core        settings, bounded logging, diagnostics, startup registration
src/AudioBridge.Bluetooth   A2DP sink integration + reconnect state machine
src/AudioBridge.Audio       WASAPI engine: capture, resample, mix, limit, route, volumes
src/AudioBridge.Service     bridge orchestrator (lifecycle, power events, notifications)
src/AudioBridge.Nova        AudioBridge Nova — redesigned one-screen WPF interface
src/AudioBridge.App         AudioBridge Classic — acrylic card WPF interface
src/AudioBridge.Probe       hardware feasibility / diagnostics CLI
tests/AudioBridge.Tests     xUnit unit tests (34)
installer/                  WiX v5 per-user MSI definitions (Nova + Classic)
build/                      build / test / package / clean / icon scripts
docs/                       architecture, feasibility, testing, troubleshooting, privacy, signing
assets/                     app icon and window image
```

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — components, data flow, threading, COM interop policy
- [docs/FEASIBILITY.md](docs/FEASIBILITY.md) — A2DP sink feasibility report and API constraints
- [docs/TESTING.md](docs/TESTING.md) — unit tests, hardware matrix, acceptance checklist
- [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) — common problems and complete removal
- [docs/PRIVACY.md](docs/PRIVACY.md) — data handling
- [docs/SIGNING.md](docs/SIGNING.md) — optional code-signing guidance
- [CHANGELOG.md](CHANGELOG.md)

## Contributing

Bug reports and pull requests are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). Please keep the project honest: no fake/placeholder features, no telemetry, no network calls.

## License

MIT — see [LICENSE](LICENSE).
