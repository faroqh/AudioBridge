using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AudioBridge.Bluetooth;
using AudioBridge.Core;
using AudioBridge.Service;

namespace AudioBridge.Nova;

internal sealed class DeviceItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public override string ToString() => Name;
}

internal sealed class OutputItem
{
    /// <summary>null = follow the system default.</summary>
    public string? Id { get; init; }
    public required string Name { get; init; }
    public override string ToString() => Name;
}

/// <summary>
/// View model for the redesigned (Liquid Glass) UI. Pulls state from <see cref="BridgeService"/>
/// on every status change plus a 1 s timer, and writes user input straight through.
///
/// UI mapping (redesign brief 2026-12-18):
///  - Bluetooth button      -> service.SetEnabled (existing enable/disable, radio-aware tooltip)
///  - Device dropdown       -> existing device list; selecting a device connects to it
///  - Device X button       -> existing Disconnect
///  - Settings (morph view) -> ONE volume slider (Android volume, per user decision)
///                              + the existing output-device selector
///  - Window X button       -> hide to tray (existing behavior; App.MinimizeToTray)
///  - Media buttons         -> REMOVED per user decision (phone-side AVRCP transport has
///                              no public Windows API; no fakes shipped)
///  - Windows/Master volumes-> backend-only now (persisted + applied, no UI surface)
/// </summary>
internal sealed class AppViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly BridgeService _service;
    private readonly ILogger _log;
    private readonly DispatcherTimer _pollTimer;
    private readonly RelayCommand _toggleBluetoothCommand;
    private readonly RelayCommand _toggleRadioCommand;
    private readonly RelayCommand _disconnectDeviceCommand;
    private readonly RelayCommand _forgetCommand;
    private bool _refreshing;
    private bool _disposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ------------------------------------------------------------------ status

    private string _bluetoothStateText = "...";
    public string BluetoothStateText { get => _bluetoothStateText; private set => Set(ref _bluetoothStateText, value); }

    private bool _isBridgeEnabled;
    public bool IsBridgeEnabled { get => _isBridgeEnabled; private set => Set(ref _isBridgeEnabled, value); }

    private bool _isPhoneConnected;
    public bool IsPhoneConnected { get => _isPhoneConnected; private set => Set(ref _isPhoneConnected, value); }

    private string _bluetoothToolTip = string.Empty;
    public string BluetoothToolTip { get => _bluetoothToolTip; private set => Set(ref _bluetoothToolTip, value); }

    /// <summary>Resource key for the Bluetooth icon tint (accent when the bridge is active).</summary>
    private string _bluetoothIconKey = "ThemeTextPrimary";
    public string BluetoothIconKey { get => _bluetoothIconKey; private set => Set(ref _bluetoothIconKey, value); }

    private string _deviceToolTip = "Select a phone to connect";
    public string DeviceToolTip { get => _deviceToolTip; private set => Set(ref _deviceToolTip, value); }

    /// <summary>True when the Windows Bluetooth radio is on (drives the BT button state).</summary>
    private bool _isRadioOn;
    public bool IsRadioOn { get => _isRadioOn; private set => Set(ref _isRadioOn, value); }

    private string _bluetoothRadioToolTip = "Turn Bluetooth on";
    public string BluetoothRadioToolTip { get => _bluetoothRadioToolTip; private set => Set(ref _bluetoothRadioToolTip, value); }

    /// <summary>Status pill text: "Bridge connected" / "Ready to connect" / "Bridge disabled".</summary>
    private string _statusPillText = "Ready to connect";
    public string StatusPillText { get => _statusPillText; private set => Set(ref _statusPillText, value); }

    /// <summary>Footer bridge state text.</summary>
    private string _bridgeStateText = "Bridge disabled";
    public string BridgeStateText { get => _bridgeStateText; private set => Set(ref _bridgeStateText, value); }

    /// <summary>Helper line under the output selector in the settings view.</summary>
    private string _outputHintText = "Follows the default playback device in Windows.";
    public string OutputHintText { get => _outputHintText; private set => Set(ref _outputHintText, value); }

    /// <summary>Path data for the current theme's icon (screen/sun/moon) in the header button.</summary>
    public string ThemeIconData => ThemeName switch
    {
        "Light" => "M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0ZM12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19m0-14-1.5 1.5m-11 11L5 19",
        "Dark" => "M20.8 14A9 9 0 0 1 10 3.2 9 9 0 1 0 20.8 14z",
        _ => "M5 4h14a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2ZM8 21h8m-4-4v4",
    };

    /// <summary>Compact status line: only shown for important messages (errors, fallbacks, retries).</summary>
    private string _compactStatus = string.Empty;
    public string CompactStatus { get => _compactStatus; private set => Set(ref _compactStatus, value); }

    private string _statusMessage = string.Empty;
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }

    private string _statusBrushKey = "ThemeStatusIdle";
    public string StatusBrushKey { get => _statusBrushKey; private set => Set(ref _statusBrushKey, value); }

    public string VersionText => $"v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "dev"}";

    // ------------------------------------------------------------------ devices & output

    public System.Collections.ObjectModel.ObservableCollection<DeviceItem> DeviceList { get; } = new();

    private DeviceItem? _selectedDevice;
    public DeviceItem? SelectedDevice
    {
        get => _selectedDevice;
        set { if (Set(ref _selectedDevice, value)) RaiseCommandStates(); }
    }

    public System.Collections.ObjectModel.ObservableCollection<OutputItem> Outputs { get; } = new();

    private OutputItem? _selectedOutputItem;
    public OutputItem? SelectedOutputItem
    {
        get => _selectedOutputItem;
        set
        {
            if (value is not null && _selectedOutputItem is not null && _selectedOutputItem.Id == value.Id) return;
            if (!Set(ref _selectedOutputItem, value)) return;
            _service.SelectOutput(value?.Id);
        }
    }

    // ------------------------------------------------------------------ volumes (0..100)

    /// <summary>Android volume â€” the single slider in the settings view (per user decision).</summary>
    private int _androidVolumePct = 100;
    public int AndroidVolumePct
    {
        get => _androidVolumePct;
        set { if (Set(ref _androidVolumePct, Math.Clamp(value, 0, 100))) _service.SetAndroidVolume(value / 100.0); }
    }

    /// <summary>
    /// Windows (endpoint) volume â€” backend-only after the redesign; still persisted/applied.
    /// Write-through happens only on user actions, never on mirrored refreshes: writing the
    /// mirrored value back could jump the real volume to 100% if an endpoint read ever failed.
    /// </summary>
    private int _windowsVolumePct = 100;
    public int WindowsVolumePct
    {
        get => _windowsVolumePct;
        set
        {
            if (!Set(ref _windowsVolumePct, Math.Clamp(value, 0, 100))) return;
            if (!_refreshing) _service.SetWindowsVolume(value / 100.0);
        }
    }

    /// <summary>Master volume â€” backend-only after the redesign; still persisted/applied.</summary>
    private int _masterVolumePct = 100;
    public int MasterVolumePct
    {
        get => _masterVolumePct;
        set { if (Set(ref _masterVolumePct, Math.Clamp(value, 0, 100))) _service.SetMasterVolume(value / 100.0); }
    }

    // ------------------------------------------------------------------ legacy settings properties
    // (The redesigned settings view shows only the Android slider + output selector, per the
    //  brief. These remain wired to the service for future use / diagnostics and are harmless.)

    private bool _startWithWindows;
    public bool StartWithWindows { get => _startWithWindows; set { if (Set(ref _startWithWindows, value) && !_refreshing) { _service.Startup.SetEnabled(value, Environment.ProcessPath ?? "AudioBridge.exe", _service.Settings.StartMinimized); _service.Store.Update(s => s.StartWithWindows = value); } } }

    private bool _startMinimized;
    public bool StartMinimized { get => _startMinimized; set { if (Set(ref _startMinimized, value) && !_refreshing) _service.Store.Update(s => s.StartMinimized = value); } }

    private bool _openBluetoothOnStartup;
    public bool OpenBluetoothOnStartup { get => _openBluetoothOnStartup; set { if (Set(ref _openBluetoothOnStartup, value) && !_refreshing) _service.Store.Update(s => s.OpenBluetoothOnStartup = value); } }

    private bool _autoReconnect = true;
    public bool AutoReconnect { get => _autoReconnect; set { if (Set(ref _autoReconnect, value) && !_refreshing) _service.Store.Update(s => s.AutoReconnect = value); } }

    private int _reconnectDelaySeconds = 5;
    public int ReconnectDelaySeconds { get => _reconnectDelaySeconds; set { if (Set(ref _reconnectDelaySeconds, value) && !_refreshing) _service.Store.Update(s => s.ReconnectDelaySeconds = value); } }

    private bool _restoreOutputDevice = true;
    public bool RestoreOutputDevice { get => _restoreOutputDevice; set { if (Set(ref _restoreOutputDevice, value) && !_refreshing) { _service.Store.Update(s => s.RestoreOutputDevice = value); _service.SetRestoreOutputDevice(value); } } }

    public string[] ThemeOptions { get; } = { "System", "Light", "Dark" };

    private string _themeName = "System";
    public string ThemeName
    {
        get => _themeName;
        set
        {
            if (!Set(ref _themeName, value)) return;
            Raise(nameof(ThemeIconData));
            if (!_refreshing)
            {
                var theme = Enum.TryParse<AppTheme>(value, out var parsed) ? parsed : AppTheme.System;
                _service.Store.Update(s => s.Theme = theme);
                ThemeManager.Apply(theme);
            }
        }
    }

    private bool _notificationsEnabled = true;
    public bool NotificationsEnabled { get => _notificationsEnabled; set { if (Set(ref _notificationsEnabled, value) && !_refreshing) _service.Store.Update(s => s.NotificationsEnabled = value); } }

    private bool _loggingEnabled = true;
    public bool LoggingEnabled { get => _loggingEnabled; set { if (Set(ref _loggingEnabled, value) && !_refreshing) _service.Store.Update(s => s.LoggingEnabled = value); } }

    private string _settingsStatus = string.Empty;
    public string SettingsStatus { get => _settingsStatus; private set => Set(ref _settingsStatus, value); }

    // ------------------------------------------------------------------ commands

    public ICommand ToggleBluetoothCommand => _toggleBluetoothCommand;

    /// <summary>Explicit "connect to the selected device" action (the small check button
    /// beside the device field). Always attempts a connection, even when the device is
    /// already the selected one.</summary>
    public ICommand ConnectSelectedCommand { get; }

    /// <summary>Toggles the SYSTEM Bluetooth radio (Windows.Devices.Radios) â€” the
    /// behavior requested for the main-window Bluetooth button (2026-12-18).</summary>
    public ICommand ToggleRadioCommand => _toggleRadioCommand;
    public ICommand DisconnectDeviceCommand => _disconnectDeviceCommand;
    public ICommand OpenBluetoothCommand { get; }
    public ICommand ForgetCommand => _forgetCommand;
    public ICommand ResetSettingsCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }

    public AppViewModel(BridgeService service, ILogger log)
    {
        _service = service;
        _log = log;

        _toggleBluetoothCommand = new RelayCommand(_ => _service.SetEnabled(!_service.IsEnabled));

        _toggleRadioCommand = new RelayCommand(async _ =>
        {
            await _service.ToggleRadioAsync();
            RaiseCommandStates();
        });

        ConnectSelectedCommand = new RelayCommand(_ =>
        {
            var target = SelectedDevice?.Id ?? _service.Settings.LastConnectedDeviceId;
            if (!string.IsNullOrEmpty(target)) _service.Connect(target);
        });

        _disconnectDeviceCommand = new RelayCommand(_ => _service.Disconnect(),
            _ => _service.IsPhoneConnected);

        _forgetCommand = new RelayCommand(_ =>
        {
            if (SelectedDevice is { } device) _ = ForgetAsync(device.Id);
        }, _ => SelectedDevice is not null);

        OpenBluetoothCommand = new RelayCommand(_ => _service.OpenBluetoothSettings());
        ResetSettingsCommand = new RelayCommand(_ => ResetSettings());
        CopyDiagnosticsCommand = new RelayCommand(_ => CopyDiagnostics());

        _service.StatusChanged += OnServiceStatusChanged;

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _pollTimer.Tick += (_, _) =>
        {
            try { Refresh(); }
            catch (Exception ex) { _log.Error("Refresh failed.", ex); }
        };
        _pollTimer.Start();

        Refresh();
    }

    private async Task ForgetAsync(string deviceId)
    {
        await _service.ForgetAsync(deviceId);
    }

    /// <summary>User picked a device in the dropdown: select it and connect (existing Connect API).</summary>
    public void UserSelectDevice(DeviceItem? device)
    {
        SelectedDevice = device;
        if (_service.IsEnabled && device is not null)
            _service.Connect(device.Id);
        RaiseCommandStates();
    }

    private void OnServiceStatusChanged()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Refresh();
        else dispatcher.BeginInvoke(Refresh);
    }

    // ------------------------------------------------------------------ refresh

    public void Refresh()
    {
        var s = _service;
        _refreshing = true;
        try
        {
            BluetoothStateText = s.BluetoothState;
            IsBridgeEnabled = s.IsEnabled;
            IsPhoneConnected = s.IsPhoneConnected;
            StatusMessage = s.StatusMessage ?? string.Empty;
            CompactStatus = IsImportantStatus(s.Phase, StatusMessage) ? StatusMessage : string.Empty;
            BluetoothToolTip = BuildBluetoothToolTip();
            IsRadioOn = s.IsRadioOn;
            BluetoothRadioToolTip = s.IsRadioOn
                ? "Turn Bluetooth off for this device"
                : "Turn Bluetooth on for this device";
            BluetoothIconKey = s.IsRadioOn ? "ThemeAccent" : "ThemeMuted";
            StatusPillText = s.IsPhoneConnected
                ? "Bridge connected"
                : s.IsEnabled ? "Ready to connect" : "Bridge disabled";
            BridgeStateText = s.IsEnabled ? "Bridge enabled" : "Bridge disabled";
            OutputHintText = SelectedOutputItem is null || SelectedOutputItem.Id is null
                ? "Follows the default playback device in Windows."
                : "Routes phone audio to this playback device.";
            DeviceToolTip = s.IsPhoneConnected
                ? $"Connected â€” {s.ConnectedDeviceName ?? "phone"}"
                : SelectedDevice is not null
                    ? $"{SelectedDevice.Name} â€” select to connect"
                    : "No device paired yet â€” pair your phone in Windows Bluetooth settings";
            StatusBrushKey = s.Phase switch
            {
                BridgePhase.Connected => "ThemeStatusConnected",
                BridgePhase.Connecting or BridgePhase.Backoff => "ThemeStatusWarning",
                BridgePhase.GivingUp => "ThemeStatusError",
                _ => "ThemeStatusIdle",
            };

            SyncDevices(s);
            SyncOutputs(s);

            WindowsVolumePct = (int)Math.Round(s.WindowsVolume * 100);
            AndroidVolumePct = (int)Math.Round(s.AndroidVolume * 100);
            MasterVolumePct = (int)Math.Round(s.MasterVolume * 100);

            var cfg = s.Settings;
            StartWithWindows = s.Startup.IsEnabled;
            StartMinimized = cfg.StartMinimized;
            OpenBluetoothOnStartup = cfg.OpenBluetoothOnStartup;
            AutoReconnect = cfg.AutoReconnect;
            ReconnectDelaySeconds = cfg.ReconnectDelaySeconds;
            RestoreOutputDevice = cfg.RestoreOutputDevice;
            ThemeName = cfg.Theme.ToString();
            NotificationsEnabled = cfg.NotificationsEnabled;
            LoggingEnabled = cfg.LoggingEnabled;
        }
        finally
        {
            _refreshing = false;
        }

        RaiseCommandStates();
    }

    private static bool IsImportantStatus(BridgePhase phase, string message)
    {
        if (phase is BridgePhase.GivingUp or BridgePhase.Backoff) return true;
        if (string.IsNullOrWhiteSpace(message)) return false;

        string[] hints =
        {
            "fail", "could not", "lost", "did not appear", "disconnected",
            "fell back", "no output", "underrun",
        };
        return hints.Any(h => message.Contains(h, StringComparison.OrdinalIgnoreCase));
    }

    private string BuildBluetoothToolTip()
    {
        var radio = _service.BluetoothState;
        if (!string.Equals(radio, "On", StringComparison.OrdinalIgnoreCase))
            return $"Windows Bluetooth is {radio.ToLowerInvariant()} â€” turn it on to use AudioBridge.";

        if (!_service.IsEnabled)
            return "AudioBridge is disabled â€” click to enable it (auto-reconnects your last phone).";

        return _service.IsPhoneConnected
            ? $"Connected to {_service.ConnectedDeviceName ?? "phone"} â€” click to disable AudioBridge."
            : "AudioBridge is active â€” pick a device to connect. Click to disable.";
    }

    private void SyncDevices(BridgeService s)
    {
        if (s.Devices.Select(d => d.Id).SequenceEqual(DeviceList.Select(d => d.Id))) return;

        var selectedId = SelectedDevice?.Id;
        DeviceList.Clear();
        foreach (var d in s.Devices)
            DeviceList.Add(new DeviceItem { Id = d.Id, Name = d.DisplayName });

        SelectedDevice = DeviceList.FirstOrDefault(d => d.Id == selectedId) ?? DeviceList.FirstOrDefault();
    }

    private void SyncOutputs(BridgeService s)
    {
        var desired = new List<OutputItem> { new() { Id = null, Name = "System default" } };
        foreach (var o in s.Outputs)
        {
            var suffix = o.IsDefault && o.Id == s.SelectedOutput?.Id ? "  (default)" : string.Empty;
            desired.Add(new OutputItem { Id = o.Id, Name = o.DisplayName + suffix });
        }

        if (!desired.Select(o => o.Id + o.Name).SequenceEqual(Outputs.Select(o => o.Id + o.Name)))
        {
            var selectedId = SelectedOutputItem?.Id;
            Outputs.Clear();
            foreach (var o in desired) Outputs.Add(o);
            SetSelectedOutputFromEngine(Outputs.FirstOrDefault(o => o.Id == selectedId) ?? Outputs[0]);
            return;
        }

        // Follow the engine's actual selection (e.g. after an automatic fallback).
        var engineId = s.SelectedOutput?.Id;
        if (SelectedOutputItem?.Id != engineId)
            SetSelectedOutputFromEngine(Outputs.FirstOrDefault(o => o.Id == engineId));
    }

    private void SetSelectedOutputFromEngine(OutputItem? item)
    {
        Set(ref _selectedOutputItem, item);
    }

    // ------------------------------------------------------------------ settings actions

    private void ResetSettings()
    {
        _service.Store.ResetToDefaults();
        var cfg = _service.Store.Current;
        _service.SelectOutput(cfg.OutputDeviceId);
        _service.SetAndroidVolume(cfg.AndroidVolume);
        _service.SetMasterVolume(cfg.MasterVolume);
        _service.SetRestoreOutputDevice(cfg.RestoreOutputDevice);
        ThemeManager.Apply(cfg.Theme);
        SettingsStatus = "Settings reset to defaults.";
        Refresh();
    }

    private void CopyDiagnostics()
    {
        try
        {
            Clipboard.SetText(_service.BuildDiagnostics());
            SettingsStatus = "Diagnostics copied to the clipboard.";
        }
        catch (Exception ex)
        {
            SettingsStatus = $"Could not copy diagnostics: {ex.Message}";
        }
    }

    private void RaiseCommandStates()
    {
        _disconnectDeviceCommand.RaiseCanExecuteChanged();
        _forgetCommand.RaiseCanExecuteChanged();
    }

    // ------------------------------------------------------------------ INotifyPropertyChanged

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Stop();
        _service.StatusChanged -= OnServiceStatusChanged;
        GC.SuppressFinalize(this);
    }
}