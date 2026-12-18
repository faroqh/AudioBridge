# Changelog

All notable changes to this project are documented here.
Format follows Keep a Changelog; the project adheres to semantic versioning.

## [1.0.0] - 2026-12-18

### Added
- **AudioBridge Nova** — second, completely redesigned interface shipping next to the
  classic app: fixed-size 560×362 one-screen console with painted aurora themes
  (Light / Dark / System), state-colored status card border (teal glow when connected,
  pulsing amber while connecting, grey when idle, rose on give-up), phone/output
  selectors, phone volume slider, More settings sheet, and a custom themed tray menu
  (Open / Enable-Disable bridge / Reconnect / Exit).
- Separate Nova identity: `AudioBridgeNova.exe`, own mutex, IPC pipe, settings/logs
  folder (`%LocalAppData%\AudioBridgeNova`), tray icon label, and per-user MSI
  (`AudioBridgeNova-1.0.0-win-x64-Setup.msi`) with its own UpgradeCode so it installs
  side by side with Classic.
- Media transport buttons are not shown in Nova (no public Windows API for AVRCP
  transport); no placeholder controls.
- GitHub-ready project: rewritten README with screenshots, CI workflow (build + tests),
  tag-driven release workflow that builds and attaches both MSIs, contributing and
  security notes.

### Changed
- Nova status card reserves two lines for status messages and the window has a fixed
  size, so the layout never shifts when messages appear/disappear.
- Settings rows in Nova use label-left / switch-right full-row toggles; Appearance
  options are real buttons and switch themes reliably.
- Both MSI installers now place `assets\AudioBridge.ico` and `assets\AudioBridge.png`
  in the `assets` subfolder the apps load them from, and publish compressed
  single-file Release executables without debug symbols.
- Nova registers its "Start with Windows" entry under its own `AudioBridgeNova` Run
  value so it never overwrites the classic app's autostart entry.
- Version bumped to 1.0.0 across assemblies, installers and package scripts.

### Fixed
- Fixed garbled punctuation (em dash / ellipsis) in Nova tooltips, notifications and
  tray text caused by a source encoding issue.
- Removed dead native tray-menu code and unused theme accent helper from Nova.

## [0.2.0] - 2026-12-18

### Changed
- Complete UI redesign of the classic app per the "Liquid Glass" brief: compact
  borderless glass window that follows Windows light/dark mode and accent color; two
  main sections (Bluetooth/Settings/Minimize button row + grouped device selector with
  disconnect X); in-window glass dropdowns; the separate settings window was removed.
- Settings morph out of the Settings button into a full-window glass panel (eased,
  reversible, double-click-guarded, respects the Windows reduced-motion setting)
  containing exactly one volume slider (Android volume) and the output-device selector.
- Selecting a device in the dropdown connects to it; the device dropdown's context menu
  preserves Forget device and adds Copy diagnostics / Reset settings.
- Window X button minimizes to tray; tray menu unchanged.

### Removed
- Media transport buttons (Previous/Play/Pause/Next): phone-side AVRCP transport has
  no public Windows API; removed instead of shipping stubs.
- Main-window volume sliders and status rows. Windows/Master volumes remain
  backend-only (persisted + applied).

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
- Reconnection policy with exponential backoff (5/10/20/40/60 s cap), give-up after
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
- Documentation: feasibility report, architecture, testing (matrix + acceptance test),
  troubleshooting, privacy statement, signing guidance.
