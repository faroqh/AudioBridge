# AudioBridge Troubleshooting

First step for anything audio-related: copy diagnostics (**Nova: More → Copy
diagnostics**; **Classic: right-click the device dropdown → Copy diagnostics**) or run
`AudioBridge.Probe`. The report contains status, settings, endpoint list and the log
tail — it is purely local and safe to share. Logs live in `%LocalAppData%\AudioBridgeNova\logs`
(Nova) or `%LocalAppData%\AudioBridge\logs` (Classic).

## Phone never appears in the device list

- The list shows devices that support audio playback connections. Pair the phone first:
  **Settings → Bluetooth & devices → Add device → Bluetooth** (Nova: **More → Open
  Bluetooth settings**).
- Turn the phone's Bluetooth on and keep it nearby; unpaired/out-of-range phones do not
  appear.
- Adapter problems: Device Manager → Bluetooth → your adapter → uninstall device, then
  reboot (Windows re-installs the driver). Vendor "suite" software sometimes replaces
  the Microsoft stack — prefer the Microsoft stack for A2DP sink support.

## Connect fails / times out

- The phone may be busy with another audio device (car kit, earbuds). Disconnect it
  there first.
- Some USB Bluetooth dongles with vendor stacks lack the A2DP **sink** role; test with
  the built-in adapter or a Microsoft-stack-compatible dongle (CSR4.0-class Harmony
  stacks are known to work).
- Check the log: `EnableAsync failed` means the sink could not be activated for the
  device; `OpenAsync failed/timed out` means the connection itself failed.

## Connected but no audio / "audio sink endpoint did not appear"

Windows only exposes the A2DP capture endpoint while the phone is actually playing audio.

1. Start playing music or a video on the phone, then press **Reconnect** (Nova/Classic:
   tray menu → Reconnect, or toggle the bridge switch off and on).
2. Check the status line: if it still says the sink endpoint did not appear, fully exit
   the app, toggle Windows Bluetooth off/on, restart the app, reconnect.
3. Verify the output device selection and that Windows volume for that output is not
   muted/zero.
4. Play something on the phone at a reasonable media volume (the phone's own volume
   applies, like a Bluetooth speaker).
5. Re-pairing the phone is rarely needed; try it only if steps 1–4 fail.

## Hearing the phone audio twice (echo/doubling)

Windows sometimes plays the A2DP stream itself in addition to the bridged copy.
AudioBridge mutes that session automatically (best-effort). If doubling persists:

- Reconnect once (disconnect + connect) — suppression re-evaluates on each connect.
- Check the log: it shows whether a session was muted or reported as "not muted
  (policy: system/Bluetooth sessions only)".

## Audio dropouts / crackling

- The log counts underruns ("Phone audio underrun … buffered: N"). Frequent underruns
  usually mean a busy system or a flaky Bluetooth link: move the phone closer, disable
  other BT audio devices, or use a 48 kHz output device.
- USB hubs can cause DAC dropouts — connect the DAC directly.

## Output device disappeared / changed

- AudioBridge falls back to the system default automatically (one notification) and
  restores the selected device when it returns (Classic setting).

## Reconnection keeps failing

- After 5 consecutive failures AudioBridge stops and shows a Retry action (by design —
  it will not hammer the adapter). Fix the underlying cause (phone range/power, adapter)
  then press **Reconnect** (tray menu or window button).
- If Windows Bluetooth is off, AudioBridge waits; it never overrides your radio choice.

## Both AudioBridge Classic and Nova are installed

They are independent apps with separate settings, logs and executables, but they share
the PC's single Bluetooth A2DP sink. Only one can hold the phone connection at a time;
if the other shows ready/backoff, disable or exit it, or just use one app.

## Complete removal (beyond the uninstaller)

```powershell
# 1) Uninstall (Settings → Apps, or from an elevated/plain prompt with the product code)
msiexec /x "{product-code-from-Settings-Apps}" /qb

# 2a) Remove Nova leftovers (settings, logs; kept by default)
Remove-Item "$env:LOCALAPPDATA\AudioBridgeNova" -Recurse -Force

# 2b) Remove Classic leftovers (settings, logs; kept by default)
Remove-Item "$env:LOCALAPPDATA\AudioBridge" -Recurse -Force

# 3) Remove start-with-Windows entries if you enabled them
Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" `
    -Name "AudioBridgeNova" -ErrorAction SilentlyContinue
Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" `
    -Name "AudioBridge" -ErrorAction SilentlyContinue

# 4) Optional: forget the PC on the phone (Settings → Bluetooth → your PC → Forget),
#    and remove the PC's pairing on Windows if desired.
```

AudioBridge installs no drivers, services, or virtual devices — there is nothing else
to remove.
