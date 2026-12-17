# AudioBridge Feasibility Report

Date: 2026-12-17 · Verified on: Windows 11 Pro, build 26200 (x64), .NET SDK 8.0.4xx

## The core question

**Can a Windows PC act as a Bluetooth A2DP audio sink using public APIs, with no
companion app on the Android phone, no kernel driver and no code signing?**

**Yes.** Windows ships a documented, public WinRT API for exactly this scenario.

## The API

`Windows.Media.Audio.AudioPlaybackConnection` (Windows 10 version 2004 / build 19041
and later, including all Windows 11 builds):

- `GetDeviceSelector()` / `DeviceInformation.CreateWatcher(...)` — enumerate paired
  devices that can host an audio playback connection (phones, tablets, ...).
- `TryCreateFromId(deviceId)` + `StartAsync()` — tell Windows this app wants incoming
  audio from the device; this is what makes the PC visible to the phone as an audio
  device in the phone's own Bluetooth settings.
- `OpenAsync()` / `Close()` / `Dispose()` — connect/disconnect; on success "any audio
  that is playing on the remote device [is] heard on the local device".
- `StateChanged` — connection lifecycle events.

Microsoft's own documentation ("Enable audio playback from remote Bluetooth-connected
devices", learn.microsoft.com) describes this as the intended mechanism: *"The
enabling of the underlying Bluetooth A2DP sink is managed by apps."* The OS Bluetooth
stack performs all radio work, A2DP/AVDTP protocol handling, codec negotiation
(SBC/AAC/aptX where supported) and decoding.

Corroboration: the open-source `AudioPlaybackConnector` project (1.6k stars) and
Microsoft's historical "Bluetooth Audio Receiver" Store app are built on this same
public API — proof it works from ordinary (unpackaged) desktop applications.

## Where the received audio surfaces

When the sink connection is open, the Windows Bluetooth stack exposes the decoded
phone audio as a **capture endpoint** named `... <DeviceName> A2DP SNK` (visible in
Windows' endpoint list; this was verified on the development machine, which carried
stale `Microphone (N- Redmi Note 8 Pro A2DP SNK)` endpoints from earlier sink
sessions). AudioBridge captures that endpoint with standard WASAPI, which yields the
decoded PCM stream for mixing and volume control.

## Consequences

| Requirement | Status |
|---|---|
| PC appears as an audio device in the phone's Bluetooth settings | Yes — via `StartAsync` (A2DP sink activation) |
| No companion app on Android | Yes — standard A2DP; the phone needs nothing installed |
| No kernel driver | Yes — user-mode WinRT + WASAPI only |
| No code signing / test-signing mode | Yes — nothing kernel-mode, nothing that requires signing |
| Works on Windows 10 (2004+) and Windows 11, x64 | Yes — API contract since build 19041 |
| Mix with normal Windows audio | Yes — the bridge renders processed phone audio to the output device in shared mode; the Windows audio engine mixes it with all other app audio automatically |
| Independent volumes | Partially — see "Volume semantics" below |

## Volume semantics (the honest version)

Without a virtual audio endpoint driver, per-source Windows gain is not achievable:
capturing the output device's loopback while rendering to the same device creates a
feedback path. AudioBridge therefore implements:

- **Android volume** — software gain applied to the bridged phone stream (independent,
  always works; the phone's own media volume additionally applies, as with any
  Bluetooth speaker).
- **Windows volume** — the real Windows endpoint volume of the selected output device
  (`IAudioEndpointVolume`), read/written by the app. It is device-wide (affects all
  audio on that device), which is exactly what the Windows volume slider does.
- **Master volume** — output trim for the bridged stream, followed by a hard
  anti-clipping limiter (output can never exceed -0.45 dBFS).

Since the 0.2.0 UI redesign, only the **Android volume** has a visible slider (in the
morphing Settings panel, per product decision). Windows and Master volumes remain fully
functional in the backend (persisted, applied, resettable via the device dropdown's
context menu) but have no dedicated UI surface.

A fully independent per-source "Windows gain" would require a signed virtual audio
endpoint driver. That was deliberately **not** implemented: it would add signing
cost/complexity for a marginal benefit, and the spec allows the lowest practical
solution. This is a documented limitation, not an oversight.

## Double-audio suppression

Windows may also play the incoming A2DP stream itself on the default endpoint (that
is how the simple receiver apps "just work"). AudioBridge renders its own processed
copy, so the raw Windows playback would be heard twice. AudioBridge snapshots the
endpoint's audio sessions around the moment the connection opens and mutes newly
appeared system/Bluetooth-looking sessions (restoring them on disconnect). Policy is
conservative (user applications are never muted) and best-effort; it can be disabled
in settings. **This logic is implemented and unit-tested; its live behavior against
a specific phone/adapter combination still requires the hardware test run described
in docs/TESTING.md.**

## Discoverability (limitation)

Windows — not third-party apps — controls classic Bluetooth discoverability and the
pairing UI. There is **no public API** to toggle or query "discoverable" state.
AudioBridge therefore:

- opens `ms-settings:bluetooth` for pairing (the OS makes the PC discoverable while
  the add-device flow is open),
- shows the Bluetooth radio state (on/off) via the public `Windows.Devices.Radios`
  API and respects the user's choice (never fights a disabled radio),
- lists paired audio-capable devices, lets you connect/disconnect/forget them.

The dashboard's "Discoverable" row states this honestly instead of faking a status.

## Hardware caveats

- The A2DP sink role depends on the PC's Bluetooth adapter/driver. Most modern Intel/
  Realtek/Qualcomm stacks support it; some cheap USB dongles with vendor stacks do
  not. If connections fail, test with another adapter (see TROUBLESHOOTING.md).
- Codec support (AAC/aptX vs plain SBC) is decided by the OS stack, the adapter and
  the phone — AudioBridge does not select codecs.
- Windows 11 has known connection-lifecycle quirks with this API (first connect after
  an app restart can occasionally come up silent). AudioBridge mitigates with
  re-scan/retry loops; disconnect+reconnect resolves the remainder.

## Verification status (what was actually tested)

| Item | Status |
|---|---|
| Public API exists and is usable from unpackaged .NET 8 app | Verified (compiles + runs on this machine) |
| Device selector enumerates paired audio devices | Verified (probe + app; 0 devices while phone BT off, as expected) |
| Audio endpoint enumeration, names, default tracking | Verified live (Realtek device found and named correctly) |
| WASAPI render engine starts and runs on real hardware | Verified live (render loop runs; silence-fills when no phone attached) |
| Unit tests (DSP, resampling, limiter, ring buffer, reconnect policy, settings, suppression policy) | 34/34 passing |
| Published single-file executable runs standalone | Verified live (Windows 11 build 26200) |
| MSI installer: per-user install without elevation, files + Start Menu shortcut placed | Verified live (Windows 11 build 26200, MSI log: "Installation completed successfully", return 0) |
| MSI uninstall: clean removal of files and shortcut | Verified live (return 0; user settings/logs intentionally retained) |
| Live A2DP connection to a phone + audible bridged audio | **Pending hardware run** — requires the phone's Bluetooth on; `AudioBridge.Probe` and the app are ready (docs/TESTING.md) |

No claim is made anywhere in this repository that live phone audio has been verified
until that run is recorded in docs/TESTING.md.