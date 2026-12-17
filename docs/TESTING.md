# AudioBridge Testing

## Unit tests (automated, no hardware required)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\test.ps1
# or: dotnet test tests\AudioBridge.Tests
```

Coverage map (34 tests, all passing at time of writing):

| Area | Tests |
|---|---|
| Volume mixing & clipping prevention | `SampleLimiterTests`: loud signal limited to ceiling; quiet signal unchanged; envelope recovery after loud passage |
| 44.1 kHz / 48 kHz conversion | `CubicResamplerTests`: identity pass-through; 44.1→48 length scaling; 44.1→48→44.1 round-trip RMS error < 0.02 |
| Audio buffer underflow/overflow | `AudioRingBufferTests`: round-trip; underflow zero-fill + count; overflow drops oldest + count; wrap-around ordering |
| Format conversion | `SampleConverterTests`: float32/PCM16/PCM24 round-trips; clamping; mono↔stereo remap |
| Bluetooth adapter unavailable / unexpected disconnect / manual disconnect / sleep-resume / restart | `ReconnectControllerTests`: backoff doubling + 60 s cap; give-up after 5 with single event; manual disconnect stops retries until user retry; adapter-off defers + adapter-on requests attempt; resume requests attempt; open resets budget; disabled ignores everything |
| Settings persistence | `SettingsStoreTests`: round-trip; clamping; corrupt file → defaults; reset; version migration |
| Windows startup behavior | `StartupManagerTests`: Run-key command with/without `--minimized`; disable removes entry |
| Double-audio suppression policy | `SuppressionPolicyTests`: new-session diffing (id and pid/name matching); system/Bluetooth sessions suppressed; user apps never suppressed |

## Hardware test matrix

Run manually on each combination (record results in the table below):

| # | Windows | Adapter | Phone | Output | Codecs expected |
|---|---|---|---|---|---|
| 1 | Windows 10 22H2 (build 19045) | Built-in Intel | Android (SBC) | 3.5 mm wired | SBC |
| 2 | Windows 11 23H2+ | Built-in Intel/AMD | Android | USB headphones | SBC/AAC |
| 3 | Windows 11 24H2+ | USB Bluetooth dongle (CSR4.0-class) | Android | USB DAC | SBC |
| 4 | Windows 10 2004 (build 19041, minimum) | Built-in | Android | 3.5 mm | SBC |
| 5 | Windows 11 | Built-in | Android (AAC-capable) | BT headphones on PC (as output) | AAC if stack allows |

| Result entry | Date | Machine | Passed | Notes |
|---|---|---|---|---|
| Installer install/uninstall (not a BT matrix row) | 2026-12-17 | Windows 11 build 26200, x64 | Yes | Per-user MSI, no elevation; install + uninstall verified via MSI logs and filesystem checks |
| App smoke run (render engine, tray, window, endpoints) | 2026-12-17 | Windows 11 build 26200, Realtek HD Audio | Yes | Render loop runs; silence-fills correctly with no phone attached |
| _(fill in per BT run)_ | | | | |

## End-to-end acceptance test (20 steps)

Preconditions: Windows 10 2004+/11, Bluetooth adapter, phone paired in Windows
Bluetooth settings, wired/USB output connected.

1. Install the app (MSI or `dotnet run`).
2. Connect wired/USB headphones to the PC.
3. Open Android Bluetooth settings.
4. Select pairing/discoverability in AudioBridge (opens Windows Bluetooth settings).
5. Pair the Android phone (in Windows settings, if not already paired).
6. Play audio on the phone.
7. Verify it is audible through the wired headphones.
8. Play Windows audio at the same time.
9. Verify both sources are audible together.
10. Open Settings (morph animation): adjust the Android volume slider — the only
    volume control in the redesigned UI (Windows/Master volumes remain backend-applied;
    see FEASIBILITY.md).
11. Close the window; verify the app remains in the tray.
12. Confirm the Bluetooth connection remains active (phone shows connected; audio continues).
13. Play audio after sleep/resume.
14. Temporarily disable Bluetooth (Windows) and re-enable it.
15. Verify the app reconnects after automatic interruptions (backoff ≤ 60 s; one
    notification per event class).
16. Manually disconnect (app button or phone side); verify the app does NOT repeatedly
    reconnect; press Reconnect to reconnect deliberately.
17. Disconnect the output headphones; verify safe fallback to the default output with
    exactly one notification.
18. Reconnect the headphones; verify restoration (if the restore option is enabled).
19. Restart Windows; verify optional start-with-Windows behavior and that the bridge
    reconnects when auto-reconnect is enabled.
20. Exit via the tray menu; verify all AudioBridge processes stop cleanly (no lingering
    `AudioBridge.exe` in Task Manager; Windows plays audio normally).

## Redesigned UI checks (0.2.0)

- Bluetooth button toggles AudioBridge; tooltip reflects radio + connection state; icon
  tints with the Windows accent color while active.
- Settings button morphs the glass surface open from the button; the gear inside
  collapses it back; rapid double-clicks never break the animation; Windows "show
  animations" off → instant switch.
- Window X minimizes to tray; the bridge keeps running; tray Open/Reconnect still work.
- Device dropdown lists paired phones; selecting one connects; the X disconnects;
  right-click → Forget device / Copy diagnostics / Reset settings.
- Settings view: Android slider changes the phone-stream level; the output selector
  lists devices and re-routes audio; opening/closing Settings never drops the
  Bluetooth connection or resets routing.
- Theme follows Windows light/dark + accent; text stays readable on both; the glass
  surfaces remain legible against bright and dark desktops.

## Feasibility probe (hardware, CLI)

```powershell
dotnet run --project src\AudioBridge.Probe            # uses the first candidate device
dotnet run --project src\AudioBridge.Probe -- Redmi   # or match by name fragment
```

The probe: lists A2DP-sink-capable paired devices → enables + opens the sink → prints
endpoint changes → finds the `…A2DP SNK` capture endpoint → captures and measures the
phone stream for 8 s (peak/non-zero statistics) → releases the connection. Play audio
on the phone during the measurement window for a live-signal result.

## Known-quirk regression notes

- Windows 11: the first connect after an app restart can occasionally come up without
  audio (community-documented quirk of the sink API). AudioBridge mitigates with a
  10 s endpoint re-scan loop; disconnect+reconnect resolves it. Verify in matrix runs.
- Adapter/driver stacks that lack the A2DP sink role will fail at `OpenAsync` — the app
  reports this clearly and backs off (see TROUBLESHOOTING.md).