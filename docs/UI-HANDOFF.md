# AudioBridge — UI Integration Handoff (for a design/style AI)

**Purpose:** this document is the complete contract between the AudioBridge UI and its
working backend. A design AI may rewrite the *visual layer* (XAML, styles, themes,
animation bodies) using this document, but must not break the contracts listed here.
Everything described below already exists and works — the job is visual restyling,
not rewiring.

---

## 1. Project facts (read first)

- **Language/framework:** C# / .NET 8 / **WPF** (NOT Rust, NOT WinUI, NOT Avalonia).
  There is no Cargo.toml. Target framework: `net8.0-windows10.0.19041.0`.
- **Project:** `src/AudioBridge.App` (the only project a design AI should modify).
- **Zero third-party runtime dependencies.** Do not introduce NuGet packages.
- **Backend projects (NEVER modify):** `AudioBridge.Core`, `AudioBridge.Bluetooth`,
  `AudioBridge.Audio`, `AudioBridge.Service`, `AudioBridge.Probe`, `tests/`.
- Build to verify: `dotnet build AudioBridge.sln` — must stay 0 errors / 0 warnings.
- Run to verify: `dotnet run --project src\AudioBridge.App`.

### Files the design AI may change
| File | Role |
|---|---|
| `src/AudioBridge.App/MainWindow.xaml` | Main window layout (free to redesign) |
| `src/AudioBridge.App/MainWindow.xaml.cs` | **ONLY** the animation method bodies listed in §6 |
| `src/AudioBridge.App/Styles/Controls.xaml` | Control styles/templates (free to redesign) |
| `src/AudioBridge.App/Themes/Light.xaml` | Light palette (must stay key-compatible with Dark) |
| `src/AudioBridge.App/Themes/Dark.xaml` | Dark palette (must stay key-compatible with Light) |

### Files the design AI must NOT change
`App.xaml.cs` (app shell/tray/lifecycle), `AppViewModel.cs` (all state/commands),
`App.xaml` (converter registrations — may ADD resource entries only if needed),
`TrayIcon.cs`, `ThemeManager.cs`, `Converters.cs`, `RelayCommand.cs`,
`app.manifest`, `AudioBridge.App.csproj`, and all backend projects.

---

## 2. Architecture in one paragraph

`MainWindow` (XAML + thin code-behind) binds to **`AppViewModel`** (INotifyPropertyChanged,
one instance shared by the whole app). The ViewModel pulls state from **`BridgeService`**
(on its `StatusChanged` event + a 1 s DispatcherTimer) and writes user input straight
through to the service, which drives the real Bluetooth A2DP sink
(`AudioPlaybackConnection`), the WASAPI audio engine, output routing and volumes.
The code-behind handles ONLY: window dragging, the two dropdown overlays, the settings
morph animation, and three trivial button forwards. All logic lives in the ViewModel.

---

## 3. Element → code contract (the core table)

Every functional element and exactly what it binds to. **Keep these bindings (or wire
new visuals to the same members) or functionality breaks.**

| UI element | Binding / wiring | Backing member | Backend effect |
|---|---|---|---|
| Bluetooth button (icon) | `Click="BluetoothButton_Click"` → forwards to command | `ToggleBluetoothCommand` | `BridgeService.SetEnabled(bool)` — enables/disables the bridge (A2DP sink activation). Does NOT touch the Windows radio. |
| Bluetooth button (icon tint) | `Fill="{Binding BluetoothIconKey, Converter={StaticResource ThemeBrush}}"` | `BluetoothIconKey` (string: `"ThemeAccent"` when active, `"ThemeTextPrimary"` when not) | state feedback only |
| Bluetooth button (tooltip) | `ToolTip="{Binding BluetoothToolTip}"` | `BluetoothToolTip` (radio off / disabled / connected-to-X / active) | state feedback |
| Settings button (main) | `Click="SettingsButton_Click"` | code-behind `ToggleSettings()` | morphs settings surface open (no backend call; must NOT disconnect anything) |
| Settings gear inside surface | `Click="SettingsButton_Click"` (same handler) | same | morphs back to main |
| Minimize X button | `Click="MinimizeButton_Click"` → `(Application.Current as App)?.MinimizeToTray()` | — | hides window to tray; bridge keeps running |
| Device dropdown button | `Click="DeviceButton_Click"`; text `Text="{Binding SelectedDevice.Name, FallbackValue='No device paired'}"`; `ToolTip="{Binding DeviceToolTip}"` | `SelectedDevice` | opens in-window overlay |
| Device list (overlay) | `ItemsSource="{Binding DeviceList}"`, `SelectionChanged="DeviceList_SelectionChanged"` → `AppViewModel.UserSelectDevice(item)` | `DeviceList` (`ObservableCollection<DeviceItem>`) | selecting a device calls `BridgeService.Connect(deviceId)` — connects the A2DP sink |
| Device dropdown context menu | `Command="{Binding PlacementTarget.DataContext.ForgetCommand, RelativeSource={RelativeSource AncestorType=ContextMenu}}"` (+ `CopyDiagnosticsCommand`, `ResetSettingsCommand` on separate items) | `ForgetCommand` / `CopyDiagnosticsCommand` / `ResetSettingsCommand` | unpair on this PC / clipboard diagnostics / reset settings |
| Disconnect X (next to dropdown) | `Command="{Binding DisconnectDeviceCommand}"` | `DisconnectDeviceCommand` (CanExecute = `IsPhoneConnected`) | `BridgeService.Disconnect()` — disconnects the phone; app stays running |
| Settings volume slider | `Style="{StaticResource GlassSlider}"`, `Value="{Binding AndroidVolumePct, Mode=TwoWay}"` | `AndroidVolumePct` (int 0–100) | `BridgeService.SetAndroidVolume(0..1)` — software gain on the bridged phone stream |
| Settings output selector | `Click="OutputButton_Click"`; list `ItemsSource="{Binding Outputs}"`, `SelectionChanged="OutputList_SelectionChanged"` → sets `SelectedOutputItem` | `Outputs` (`ObservableCollection<OutputItem>`), `SelectedOutputItem` (setter calls `BridgeService.SelectOutput(id)`; `Id == null` = system default) | WASAPI render target switch with fallback/restore |
| Compact status line | `Text="{Binding CompactStatus}"`, `Visibility="{Binding CompactStatus, Converter={StaticResource StringToVisibility}}"` | `CompactStatus` (only non-empty for important messages: failures, fallbacks, retries) | informational |

### ViewModel members available for binding (complete list)
- Status: `BluetoothStateText`, `IsBridgeEnabled` (bool), `IsPhoneConnected` (bool),
  `BluetoothToolTip`, `BluetoothIconKey`, `DeviceToolTip`, `CompactStatus`,
  `StatusMessage`, `StatusBrushKey` (theme resource key), `VersionText`.
- Devices: `DeviceList`, `SelectedDevice` (read for display; user selection goes through
  `UserSelectDevice(DeviceItem?)` — do not bind selection side-effects yourself).
- Outputs: `Outputs`, `SelectedOutputItem` (TwoWay binding is safe — its setter routes audio).
- Volumes: `AndroidVolumePct` (the only volume with UI; TwoWay), `WindowsVolumePct` and
  `MasterVolumePct` (backend-only mirrors — **do not add sliders that write these**; the
  Windows one is deliberately guarded against write-back).
- Legacy (still wired, optional to use): `StartWithWindows`, `StartMinimized`,
  `OpenBluetoothOnStartup`, `AutoReconnect`, `ReconnectDelaySeconds`,
  `RestoreOutputDevice`, `ThemeName` (+`ThemeOptions` string[]), `NotificationsEnabled`,
  `LoggingEnabled`, `SettingsStatus`.
- Commands: `ToggleBluetoothCommand`, `DisconnectDeviceCommand`, `OpenBluetoothCommand`,
  `ForgetCommand`, `ResetSettingsCommand`, `CopyDiagnosticsCommand`.
- Item types: `DeviceItem { string Id; string Name; }` (ToString = Name),
  `OutputItem { string? Id; string Name; }`.

---

## 4. Named elements the code-behind depends on (do not rename/remove)

`MainWindow.xaml.cs` references these x:Name elements. Renaming any of them breaks
compilation or the interactions:

- `RootBorder` — drag handler attached in the constructor (`MouseLeftButtonDown`).
- `RootGrid` — coordinate space for dropdown positioning + morph target size.
- `MainContent` — faded/collapsed during the settings morph (Opacity + Visibility).
- `SettingsSurface` — the morphing glass panel (animates `Width`, `Height`, `Margin`).
- `SettingsContent` — inner panel (animates `Opacity`).
- `SettingsButton` — morph origin rect is computed from this button's position.
- `DeviceButton`, `DeviceOverlay`, `DeviceListbox` — dropdown 1.
- `OutputButton`, `OutputOverlay`, `OutputListbox` — dropdown 2.
- `DropdownBackdrop` — transparent full-window click-catcher that closes dropdowns.

If the redesign genuinely needs different structure, keep these names on equivalent
elements (a Border can be `SettingsSurface`, a Grid can be `MainContent`, etc.) and the
code-behind keeps working.

### Event handlers the XAML must keep wired (exact names)
`BluetoothButton_Click`, `MinimizeButton_Click`, `SettingsButton_Click`,
`DeviceButton_Click`, `OutputButton_Click`, `Backdrop_MouseLeftButtonDown`,
`DeviceList_SelectionChanged`, `OutputList_SelectionChanged`.

### Code-behind interaction semantics (preserve behavior, restyle freely)
- **Dropdowns** are in-window overlays (no HWND popups): `OpenDropdown(anchor, overlay)`
  positions the overlay under the anchor via `TransformToVisual(RootGrid)`; the backdrop
  closes them; `_syncingDropdown` prevents programmatic `SelectedItem` sync from
  re-triggering selection (connect) logic. Keep this flag pattern if you touch it.
- **Drag:** left-button drag on `RootBorder` moves the window; clicks originating inside
  `ButtonBase/Slider/Thumb/ListBoxItem/CheckBox/ComboBox` are excluded
  (`IsInsideInteractive`).
- **Settings morph:** `ToggleSettings()` guards with `_animating` (repeated clicks are
  ignored — required by the brief), closes dropdowns first, and honors `_reducedMotion`
  (Windows "show animations" off → instant switch via `ShowSettingsInstant`/`ShowMainInstant`).
  Opening never disconnects anything; closing never resets routing.

---

## 5. Theme system contract

- `ThemeManager.Apply(AppTheme)` swaps the merged dictionary `Themes/Light.xaml` or
  `Themes/Dark.xaml` (relative URIs `Themes/Light.xaml` / `Themes/Dark.xaml` — **keep
  these file names and paths**), then calls `ApplyAccent()`.
- `ApplyAccent()` re-tints the resource **`ThemeAccent`** with the user's Windows accent
  color (registry `ColorizationColor`, 0xAARRGGBB) by mutating the existing
  `SolidColorBrush` instance. **Therefore `ThemeAccent` must be defined as a
  `SolidColorBrush` in BOTH theme dictionaries** or accent tracking silently stops.
- All visuals must use `{DynamicResource ...}` (not StaticResource) for themed brushes
  so live theme swaps update everything.
- Existing resource keys (keep or extend; both dictionaries must define the same keys):
  `ThemeWindowBackground`, `ThemeGlassWindowBrush`, `ThemeGlassBorder`,
  `ThemeGlassHighlight`, `ThemeGlassSurface`, `ThemeGlassSurfaceHover`,
  `ThemeGlassSurfacePressed`, `ThemeGlassSurfaceStrong`, `ThemeDivider`, `ThemeSurface`,
  `ThemeSurfaceHover`, `ThemeBorder`, `ThemeTextPrimary`, `ThemeTextSecondary`,
  `ThemeAccent`, `ThemeAccentText`, `ThemeStatusConnected`, `ThemeStatusWarning`,
  `ThemeStatusError`, `ThemeStatusIdle`.
- Theme follows Windows automatically: `AppTheme.System` reads
  `AppsUseLightTheme` / `ColorizationColor` from
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`.
- Converters registered in `App.xaml` (use as-is): `ThemeBrush` (string key → brush),
  `BoolToVisibility`, `StringToVisibility`. Namespace: `clr-namespace:AudioBridge.App`.

---

## 6. Animation contract (settings morph)

The morph is implemented in `MainWindow.xaml.cs`. A design AI may **replace the bodies**
of these methods (keeping names/signatures): `AnimateSettingsOpen`, `AnimateSettingsClose`,
`ShowSettingsInstant`, `ShowMainInstant`, `AddDouble`, `AddThickness`,
`DetectReducedMotion` — and must keep `ToggleSettings()` semantics:

```csharp
private void ToggleSettings()
{
    if (_animating) return;          // double-click safety (required)
    CloseAllDropdowns();
    if (_reducedMotion) { ...instant...; return; }   // accessibility (required)
    _animating = true;
    if (!_settingsOpen) AnimateSettingsOpen(); else AnimateSettingsClose();
}
```

Requirements the brief imposes on the animation (any implementation must meet them):
- Surface grows **from the Settings button's actual rect** (current implementation uses
  `SettingsButton.TransformToVisual(RootGrid)` → start rect, animates the surface's
  `Width`/`Height`/`Margin` to fill `RootGrid`, cubic ease-in-out, ~300 ms, content
  crossfades in at ~60%).
- Fully reversible; the same gear control closes it.
- No layout jumps; glass material consistent throughout; UI thread never blocked
  (storyboards are compositor/DPI-friendly).
- Repeated clicks during a transition are ignored (`_animating` guard).
- Reduced-motion preference → instant switch.

Alternative: pure-XAML animations (triggers/storyboards) are allowed, but then remove or
neutralize the code-behind storyboard calls consistently (the named-element and
`ToggleSettings` contracts above still apply, and `SettingsSurface` must remain the
animating panel).

Current timing constants (reference): main-content fade-out 110 ms; grow 300 ms;
settings content fade-in 170 ms (begins 130 ms); close: content fade 100 ms, contract
280 ms, main fade-in 130 ms.

---

## 7. Window constraints (do not change)

- `WindowStyle="None" AllowsTransparency="True" Background="Transparent"
  ResizeMode="NoResize"` with a rounded root `Border` (shadow via `DropShadowEffect`).
- Size: compact (currently 380×320). `Title="AudioBridge"` must stay (taskbar/Alt-Tab text).
- Window icon is assigned at runtime (`assets\AudioBridge.png`) — keep the asset.
- Closing the window (Alt+F4) hides to tray (handled in `App.xaml.cs`, not the window).
- Tray menu is fixed: Open / Enable-Disable AudioBridge / Reconnect / Exit.
- High-DPI: PerMonitorV2 manifest already set; keep `UseLayoutRounding`/`TextOptions`.
- Accessibility: keep `AutomationProperties.Name` + `ToolTip` on every control and
  keyboard operability (sliders must keep a `Track`/`Thumb` template part; buttons stay
  focusable).

---

## 8. Functional acceptance checklist (after restyling)

1. Bluetooth button toggles the bridge; tooltip/icon reflect state
   (`IsBridgeEnabled`, `BluetoothStateText`, `IsPhoneConnected`).
2. Gear morphs settings open from the button; gear inside morphs back; double-clicks
   safe; opening/closing never drops the Bluetooth connection.
3. Window X → tray (process keeps running; bridge stays connected).
4. Device dropdown lists paired phones; selecting connects; overlay X disconnects;
   right-click → Forget / Copy diagnostics / Reset settings.
5. Settings slider changes the Android (phone-stream) volume audibly; output selector
   lists devices and re-routes audio; fallback/restore behavior unchanged.
6. Light/dark follows Windows; accent color shows on active states; text readable on
   both themes against varied desktops.
7. `dotnet build AudioBridge.sln` → 0 errors, 0 warnings; `dotnet test` → 34/34.

---

## 9. Current functional state of the backend (context for the design AI)

- A2DP sink connection to a paired phone is **verified working live** (Windows 11,
  Intel BT, Redmi Note 8 Pro): connect/disconnect/auto-reconnect all functional.
- Audio path detail: on the current Windows build the `…A2DP SNK` capture endpoint does
  not materialize, so the capture→mix→render pipeline is wired but idle pending the
  routing decision (see FEASIBILITY.md). The UI does not care: volumes/output selection
  still route through the engine and persist. **Do not remove any of these bindings.**
- Known pending hardware question (tracked in docs/TESTING.md): whether Windows routes
  phone audio internally to the default endpoint (audible without capture).