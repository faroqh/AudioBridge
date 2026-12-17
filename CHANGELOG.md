# Changelog

All notable changes to this project are documented here.
Format follows Keep a Changelog; the project adheres to semantic versioning.

## [0.2.0] - 2026-12-18

### Changed
- Complete UI redesign per the "Liquid Glass" brief: compact borderless glass window
  that follows Windows light/dark mode and accent color; two main sections
  (Bluetooth/Settings/Minimize button row + grouped device selector with disconnect X);
  in-window glass dropdowns; the separate settings window was removed.
- Settings now morph out of the Settings button into a full-window glass panel
  (eased, reversible, double-click-guarded, respects the Windows reduced-motion
  setting) containing exactly one volume slider (Android volume, per product decision)
  and the output-device selector. The same gear control collapses it back.
- Selecting a device in the dropdown connects to it (existing Connect API); the device
  dropdown's context menu preserves Forget device and adds Copy diagnostics / Reset
  settings so no functionality was lost.
- Window X button minimizes to tray (existing behavior); tray menu unchanged.

### Removed
- Media transport buttons (Previous/Play/Pause/Next): phone-side AVRCP transport has
  no public Windows API; removed per product decision instead of shipping stubs.
- Main-window volume sliders and status rows (per redesign brief). Windows/Master
  volumes remain backend-only (persisted + applied).

## [0.1.0] - 2026-12-17

### Added
- Initial release: AudioBridge — Bluetooth A2DP sink bridge for Windows 10 (2004+) /
  Windows 11, x64.
- A2DP sink management via the public `Windows.Media.Audio.AudioPlaybackConnection`
  API (no companion app on the phone, no drivers, no signing requirements).
- WASAPI audio engine: capture of the "…A2DP SNK" endpoint, cubic resampling
  (44.1/48 kHz and any pair), float/PCM16/PCM24/PCM32 conversion, Android + Master
  software gains, peak limiter (anti-clipping), shared-mode render to the selected
  wired/USB output with automatic fallback and optional restore.
- Independent volume controls: Android (phone stream), Windows (device endpoint
  volume), Master (trim + limiter); all persisted.
- Best-effort suppression of Windows' own A2DP playback (session diff + conservative
  system/Bluetooth policy; user apps are never muted).
- Reconnection policy with exponential backoff (5→10→20→40→60 s cap), give-up after
  5 consecutive failures with a single notification and user Retry; manual disconnect
  and disabled radio are respected; reconnect after sleep/resume, adapter restarts and
  app restarts.
- WPF dashboard (dark/light/system theme, high-DPI, keyboard accessible, minimal
  transitions) + Win32 system tray (Open / Enable-Disable / Reconnect / Exit),
  close-to-tray behavior, native balloon notifications with de-duplication.
- Settings: start with Windows (per-user Run key), start minimized, open Bluetooth
  settings on startup, auto-reconnect + delay, output device selection + restore
  option, volumes, theme, notifications, logging toggle, reset, copy diagnostics.
- Per-user MSI installer (WiX 5, no elevation), upgrade support via MajorUpgrade,
  Start Menu shortcut, documented complete removal.
- Structured bounded logging (rotating, ~10 MB cap, disableable), diagnostics report,
  hardware feasibility probe CLI (`AudioBridge.Probe`).
- 34 xUnit unit tests (DSP, resampling, limiter, ring buffer, reconnect policy,
  settings persistence, startup registration, suppression policy).
- Documentation: feasibility report, architecture, testing (matrix + 20-step
  acceptance test), troubleshooting, privacy statement, signing guidance.
- Build scripts: build / test / package (single-file publish + MSI) / clean / icon
  generation.

### Known limitations
- Windows volume is device-wide (per-source Windows gain would require a signed
  virtual audio endpoint driver; intentionally out of scope).
- Classic Bluetooth discoverability is controlled by Windows only (no public API);
  the app opens the pairing page and reports radio state honestly.
- Android volume is a software gain on the bridged stream; the phone's own media
  volume also applies.
- Codec support (SBC/AAC/aptX) depends on the Windows stack, adapter and phone.
- Live end-to-end phone verification pending (see docs/TESTING.md hardware matrix);
  everything else is verified: clean build, 34/34 unit tests, live smoke run on
  Windows 11 build 26200 (render engine running on Realtek hardware).