# AudioBridge Architecture

## Components

| Project | Responsibility |
|---|---|
| `AudioBridge.Core` | Settings (JSON, atomic writes, migration, clamping), bounded structured logging, diagnostics report, "start with Windows" (per-user Run key) |
| `AudioBridge.Bluetooth` | `A2dpSinkManager` (AudioPlaybackConnection lifecycle + device watcher), `AdapterWatcher` (Bluetooth radio state), `ReconnectController` (pure reconnect policy) |
| `AudioBridge.Audio` | WASAPI engine: `PhoneAudioSource` (A2DP SNK capture → resample → ring buffer), `WasapiRenderEngine` (shared-mode render), `AudioEngine` (orchestration, output selection/fallback/restore), `SampleLimiter`, `CubicResampler`, `AudioRingBuffer`, `SampleConverter`, `EndpointVolumeControl`, `AutoPlaybackSuppressor` |
| `AudioBridge.Service` | `BridgeService`: wires everything together; connection attempts, reconnection scheduling, capture attach/re-scan, session suppression timing, power events, notification de-duplication |
| `AudioBridge.App` | WPF dashboard + Win32 system tray (Shell_NotifyIcon P/Invoke), theme manager, single-instance IPC, close-to-tray |
| `AudioBridge.Probe` | Standalone hardware feasibility/diagnostic CLI |

## Audio data flow

```
Phone ──A2DP──▶ Windows BT stack ──▶ "…A2DP SNK" capture endpoint (decoded PCM)
                                          │  PhoneAudioSource (WASAPI capture thread)
                                          │   convert (float/PCM16/24/32 → float32)
                                          │   cubic resample (44.1 ↔ 48 kHz, any pair)
                                          │   channel remap (mono/stereo)
                                          ▼
                                    AudioRingBuffer (2 s, thread-safe,
                                    drop-oldest overflow / zero-fill underflow)
                                          │  WasapiRenderEngine (render thread, 100 ms buffer)
                                          │   Android gain → Master gain → peak limiter
                                          │   convert to device encoding
                                          ▼
                              Selected output device (WASAPI shared mode)
                                          │
              Windows audio engine mixes it with all other app audio
              (and the OS's own A2DP playback is muted by the suppressor)
                                          ▼
                              Wired / USB headphones / speakers
```

The render engine never blocks: starvation is zero-filled and counted (logged once per
episode); device invalidation (unplug) ends the run and raises `OutputLost`, which
triggers fallback selection off the render thread.

## Why not a Windows service?

`AudioPlaybackConnection` and WASAPI endpoints are per-user-session APIs; a session-0
service cannot access the user's audio endpoints or the interactive tray. The bridge
therefore runs as a per-user tray application. `AudioBridge.Service` is the in-process
service layer (lifecycle, scheduling, state aggregation) — deliberately not a Windows
Service. This is documented rather than faked.

## COM interop policy

All Core Audio access goes through AudioBridge's own interop declarations
(`src/AudioBridge.Audio/Interop/`), created via **raw `CoCreateInstance` + interface
QI** — never `[ComImport]` classes:

- On some Windows 11 builds, runtime activation of `[ComImport]` classes (e.g.
  `new MMDeviceEnumeratorComObject()`) fails with `InvalidCastException`
  (`System.__ComObject` cannot be cast to the ComImport class). The raw path is the
  most standard COM usage and works everywhere. This was observed and worked around
  during development on build 26200.
- NAudio was used initially and then removed entirely: its device enumerator hit the
  same activation failure, and 2.3.x's source-generated COM interop misbehaves on
  .NET 8. The app now has **zero third-party runtime dependencies**.
- Every GUID and vtable order in `ComInterop.cs`/`SessionInterop.cs` was verified
  against the Windows SDK IDL (microsoft/win32metadata recompiled headers, ReactOS,
  mingw-w64) and cross-checked with NAudio/EarTrumpet declarations. Several
  commonly-circulated GUIDs on the internet are malformed or wrong — do not "fix"
  these values from memory.
- `WaveFormatEx` from `GetMixFormat` is normalized (extensible subtype resolved,
  `cbSize` zeroed) because extension data does not travel with the struct and WASAPI
  `Initialize` rejects a header that claims a `cbSize` without the bytes.

## Volume semantics

- **Android volume** — software gain on the bridged phone stream (engine, pre-limiter).
- **Windows volume** — the selected device's real endpoint volume
  (`IAudioEndpointVolume::SetMasterVolumeLevelScalar`). Device-wide, like the system
  slider. Persisted for diagnostics; the live device value is the source of truth for
  the UI.
- **Master volume** — trim on the bridged stream, combined with Android gain before
  the limiter; the limiter (ceiling 0.95 ≈ -0.45 dBFS, 100 ms release) is the final
  stage, so the output can never clip.

Per-source Windows gain is intentionally out of scope: it requires a signed virtual
audio endpoint (see FEASIBILITY.md).

## Double-audio suppression

Windows may play the incoming A2DP stream itself. `AutoPlaybackSuppressor` snapshots
the default endpoint's sessions (`IAudioSessionManager2` → `IAudioSessionEnumerator` →
`IAudioSessionControl2` → `ISimpleAudioVolume`) before the connection opens and mutes
sessions that appear afterwards **and** match a conservative system/Bluetooth policy
(pid 0/4, Bluetooth-ish process or display names). User applications are never muted —
they are reported in the log instead. Everything is restored on disconnect. Policy
decisions live in a pure, unit-tested class (`SuppressionPolicy`).

## Reconnection state machine

`ReconnectController` is pure logic (no timers/IO), fully unit-tested:

```
Disabled ──SetEnabled(true)──▶ Idle
Idle/ManualOff/GivingUp/Backoff ──UserConnect/Retry──▶ Connecting ──OnOpened──▶ Connected
Connected ──OnClosedUnexpectedly──▶ Backoff (5 s → 10 → 20 → 40 → 60 cap)
Backoff ──5 consecutive failures──▶ GivingUp (one notification, user must Retry)
any ──UserDisconnect──▶ ManualOff (no automatic retries)
any ──radio off──▶ attempts deferred; radio on ──▶ fresh Connecting
any ──system resume──▶ fresh Connecting (after 3 s grace)
```

`BridgeService` owns the scheduling: `AttemptRequested` events trigger immediate
attempts; `Backoff` phases schedule one-shot timers with the computed delay.

## Threading model

- UI thread: WPF, tray callbacks (marshalled), settings window.
- Render thread (`AudioBridge.Render`): WASAPI render loop; only touches its own
  scratch buffers + the thread-safe ring buffer.
- Capture thread (`AudioBridge.Capture`): WASAPI capture loop; owns resampler/scratch.
- Timer pool: endpoint polling (2 s diff), reconnect timers, 1 s UI refresh timer.
- All cross-thread state is lock-guarded; COM references are released deterministically
  where snapshots are taken, GC-finalized otherwise.

## Settings & logging

- `%LocalAppData%\AudioBridge\settings.json` — atomic writes (tmp + replace), schema
  version with migration hook, value clamping on load, corrupt file → defaults.
- `%LocalAppData%\AudioBridge\logs\AudioBridge.log` — rotating (2 MB × 4 files ≈ 10 MB
  cap), structured lines (timestamp, level, source, message), disableable, logging
  failures are swallowed (diagnostics can never crash the app).
- No secrets, no network, no telemetry (docs/PRIVACY.md).