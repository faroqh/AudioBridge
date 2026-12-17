# AudioBridge

Stream audio from your Android phone to your Windows 10/11 PC over standard Bluetooth —
**no companion app on the phone** — and hear it together with normal Windows audio
through your wired or USB headphones/speakers.

AudioBridge makes the PC appear as an audio device in the phone's Bluetooth settings
using the public Windows A2DP sink API (`Windows.Media.Audio.AudioPlaybackConnection`,
Windows 10 2004+). Decoded phone audio is captured, mixed, volume-controlled and
routed to your selected output device. No drivers, no code signing, no telemetry, no
network access — ever.

```
 Phone (no app needed)                Windows PC
 ┌──────────────┐   Bluetooth A2DP   ┌─────────────────────────────────────────┐
 │  music/video │ ─────────────────▶ │ Windows BT stack (A2DP sink, decoding)  │
 └──────────────┘                    │        │ "…A2DP SNK" capture endpoint   │
                                     │        ▼                                │
                                     │ AudioBridge: capture → resample (44.1/48│
                                     │ kHz) → Android gain → master gain →     │
                                     │ anti-clipping limiter → WASAPI render   │
                                     │        │                                │
                                     │        ▼                                │
                                     │ Selected wired/USB output ◀── Windows   │
                                     │ audio (all other apps) mixes here too   │
                                     └─────────────────────────────────────────┘
```

## Features

- One small dashboard: Bluetooth state, active state, phone connection, output device,
  three volume sliders, connect/disconnect, settings. Dark/light/system theme, high-DPI,
  keyboard accessible, native tray with balloon notifications.
- Close button hides to tray — the bridge keeps running. Tray menu: Open,
  Enable/Disable AudioBridge, Reconnect, Exit (Exit is the only way to quit).
- Automatic reconnection with exponential backoff after drops, sleep/resume, Bluetooth
  restarts or adapter restarts; stops after 5 consecutive failures and offers Retry;
  never overrides a manual disconnect or a disabled Bluetooth radio.
- Output device selection with safe fallback: if the selected device disappears, audio
  falls back to the system default (one notification); it is restored automatically
  when the device returns (optional).
- Independent Android (phone stream), Windows (device endpoint volume) and Master
  (trim + hard anti-clipping limiter) volume control, all persisted.
- Handles 44.1 kHz and 48 kHz sources (cubic resampling), float/PCM16/PCM24/PCM32
  endpoint formats, silent-frame and underflow/overflow conditions gracefully.
- Bounded structured logging (rotating, ~10 MB cap, disableable), one-click diagnostics
  copy, per-user MSI installer with upgrade support, complete uninstall.
- Zero third-party runtime dependencies (own verified Core Audio COM interop), ~60 MB
  self-contained single-file executable.

## Known limitations (read this)

- **Windows volume is device-wide.** Per-source Windows gain would need a signed
  virtual audio driver; that was deliberately not built. The Windows slider controls
  the real endpoint volume of the selected device (like the system slider does).
- **Discoverability is Windows' job.** No public API exists to toggle/query classic
  Bluetooth discoverability; AudioBridge opens the Windows Bluetooth settings page for
  pairing and shows the radio state honestly.
- **Android volume** is a software gain on the bridged stream; the phone's own media
  volume also applies (exactly like a Bluetooth speaker).
- **Codec support** (SBC/AAC/aptX) is decided by the Windows stack, adapter and phone.
- **Live phone verification is pending** on the development machine until the hardware
  run in [docs/TESTING.md](docs/TESTING.md) is recorded. Everything else below is
  verified (build, 34 unit tests, live smoke run on Windows 11 build 26200).

## Requirements

- Windows 10 version 2004 (build 19041) or Windows 11, x64 (Intel/AMD).
- A Bluetooth adapter with A2DP sink support (most modern Intel/Realtek/Qualcomm
  stacks; see docs/TROUBLESHOOTING.md if your adapter misbehaves).
- The phone paired in Windows Bluetooth settings.
- For building from source: .NET 8 SDK. WiX 5 is installed automatically by the
  packaging script.

## Build, test, run, package

```powershell
# build (Debug)
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1

# build (Release)
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 -Release

# run the unit tests
powershell -NoProfile -ExecutionPolicy Bypass -File build\test.ps1

# run the app (development)
dotnet run --project src\AudioBridge.App

# hardware feasibility/diagnostic probe (lists devices, opens the A2DP sink,
# measures the captured phone stream)
dotnet run --project src\AudioBridge.Probe

# publish + build the per-user MSI (artifacts\AudioBridge-0.1.0-win-x64-Setup.msi)
powershell -NoProfile -ExecutionPolicy Bypass -File build\package.ps1

# clean all outputs
powershell -NoProfile -ExecutionPolicy Bypass -File build\clean.ps1
```

## Install / uninstall

```powershell
# install (per-user, no elevation required)
msiexec /i artifacts\AudioBridge-0.1.0-win-x64-Setup.msi /qb

# upgrade: run the newer MSI (same UpgradeCode replaces the old version)

# uninstall
msiexec /x {product-code} /qb
# or: Settings → Apps → AudioBridge → Uninstall
```

The uninstaller removes program files and the Start Menu shortcut. Settings and logs
(%LocalAppData%\AudioBridge) are kept by design; for complete removal also delete that
folder and, if you enabled it, the per-user Run entry
(HKCU\Software\Microsoft\Windows\CurrentVersion\Run → "AudioBridge").

## First use

1. Pair the phone: **Settings → Bluetooth & devices → Add device** (Windows controls
   discoverability; AudioBridge can open this page for you).
2. Open AudioBridge, select the phone, press **Connect**.
3. Play audio on the phone — it is bridged to your selected output device together
   with normal Windows audio.

## Repository layout

```
src/AudioBridge.Core        settings, bounded logging, diagnostics, startup registration
src/AudioBridge.Bluetooth   A2DP sink integration + reconnect state machine
src/AudioBridge.Audio       WASAPI engine: capture, resample, mix, limit, route, volumes
src/AudioBridge.Service     bridge orchestrator (lifecycle, power events, notifications)
src/AudioBridge.App         WPF dashboard + system tray (Win32, no dependencies)
src/AudioBridge.Probe       hardware feasibility/diagnostic CLI
tests/AudioBridge.Tests     xUnit unit tests (34)
installer/AudioBridge.Setup WiX v5 per-user MSI
build/                      build/test/package/clean/icon scripts
docs/                       feasibility, architecture, privacy, testing, troubleshooting,
                            signing, changelog
```

## Documentation

- [docs/FEASIBILITY.md](docs/FEASIBILITY.md) — the A2DP sink feasibility report (required reading first)
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — components, data flow, threading, COM interop policy
- [docs/TESTING.md](docs/TESTING.md) — unit tests, hardware matrix, 20-step acceptance test
- [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) — common problems and fixes
- [docs/PRIVACY.md](docs/PRIVACY.md) — what the app does and does not do with data
- [docs/SIGNING.md](docs/SIGNING.md) — code signing guidance
- [CHANGELOG.md](CHANGELOG.md)

## License

MIT — see [LICENSE](LICENSE).