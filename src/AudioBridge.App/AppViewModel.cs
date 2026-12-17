using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AudioBridge.Bluetooth;
using AudioBridge.Core;
using AudioBridge.Service;

namespace AudioBridge.App;

internal sealed class DeviceItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
}

internal sealed class OutputItem
{
    /// <summary>null = follow the system default.</summary>
    public string? Id { get; init; }
    public required string Name { get; init; }
}

/// <summary>
/// Single view model shared by the main window and the settings window. It pulls state
/// from <see cref="BridgeService"/> on every status change plus a 1 s timer (for the live
/// Windows endpoint volume), and writes user input straight through to the service.
/// </summary>
internal sealed class AppViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly BridgeService _service;
    private readonly ILogger _log;
    private readonly DispatcherTimer _pollTimer;
    private readonly RelayCommand _connectCommand;
    private readonly RelayCommand _retryCommand;
    private readonly RelayCommand _forgetCommand;
    private bool _refreshing;
    private bool _disposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ------------------------------------------------------------------ status

    private string _bluetoothStateText = "...";
    public string BluetoothStateText { get => _bluetoothStateText; private set => Set(ref _bluetoothStateText, value); }

    private string _appStateText = "...";
    public string AppStateText { get => _appStateText; private set => Set(ref _appStateText, value); }

    private string _phoneStateText = "Not connected";
    public string PhoneStateText { get => _phoneStateText; private set => Set(ref _phoneStateText, value); }

    private bool _isPhoneConnected;
    public bool IsPhoneConnected { get => _isPhoneConnected; private set => Set(ref _isPhoneConnected, value); }

    private string _statusMessage = string.Empty;
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }

    private string _statusBrushKey = "ThemeStatusIdle";
    public string StatusBrushKey { get => _statusBrushKey; private set => Set(ref _statusBrushKey, value); }

    private string _connectButtonText = "Connect";
    public string ConnectButtonText { get => _connectButtonText; private set => Set(ref _connectButtonText, value); }

    private bool _showRetry;
    public bool ShowRetry { get => _showRetry; private set => Set(ref _showRetry, value); }

    public string VersionText => $"v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "dev"}";

    // ------------------------------------------------------------------ devices & output

    public System.Collections.ObjectModel.ObservableCollection<DeviceItem> DeviceList { get; } = new();

    private DeviceItem? _selectedDevice;
    public DeviceItem? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (value is not null && _selectedDevice is not null && _selectedDevice.Id == value.Id) return;
            if (Set(ref _selectedDevice, value)) _forgetCommand.RaiseCanExecuteChanged();
        }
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

    private int _androidVolumePct = 100;
    public int AndroidVolumePct
    {
        get => _androidVolumePct;
        set { if (Set(ref _androidVolumePct, Math.Clamp(value, 0, 100))) _service.SetAndroidVolume(value / 100.0); }
    }

    private int _windowsVolumePct = 100;
    public int WindowsVolumePct
    {
        get => _windowsVolumePct;
        set { if (Set(ref _windowsVolumePct, Math.Clamp(value, 0, 100))) _service.SetWindowsVolume(value / 100.0); }
    }

    private int _masterVolumePct = 100;
    public int MasterVolumePct
    {
        get => _masterVolumePct;
        set { if (Set(ref _masterVolumePct, Math.Clamp(value, 0, 100))) _service.SetMasterVolume(value / 100.0); }
    }

    /// <summary>Set by the main window while the user is dragging/focusing the Windows slider.</summary>
    public bool IsWindowsVolumeSliderActive { get; set; }

    // ------------------------------------------------------------------ settings (write-through)

    private bool _startWithWindows;
    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (!Set(ref _startWithWindows, value) || _refreshing) return;
            _service.Startup.SetEnabled(value, Environment.ProcessPath ?? "AudioBridge.exe", _service.Settings.StartMinimized);
            _service.Store.Update(s => s.StartWithWindows = value);
            SettingsStatus = value ? "AudioBridge will start with Windows." : "Start with Windows disabled.";
        }
    }

    private bool _startMinimized;
    public bool StartMinimized
    {
        get => _startMinimized;
        set { if (!Set(ref _startMinimized, value) || _refreshing) return; _service.Store.Update(s => s.StartMinimized = value); }
    }

    private bool _openBluetoothOnStartup;
    public bool OpenBluetoothOnStartup
    {
        get => _openBluetoothOnStartup;
        set { if (!Set(ref _openBluetoothOnStartup, value) || _refreshing) return; _service.Store.Update(s => s.OpenBluetoothOnStartup = value); }
    }

    private bool _autoReconnect = true;
    public bool AutoReconnect
    {
        get => _autoReconnect;
        set { if (!Set(ref _autoReconnect, value) || _refreshing) return; _service.Store.Update(s => s.AutoReconnect = value); }
    }

    private int _reconnectDelaySeconds = 5;
    public int ReconnectDelaySeconds
    {
        get => _reconnectDelaySeconds;
        set { if (!Set(ref _reconnectDelaySeconds, value) || _refreshing) return; _service.Store.Update(s => s.ReconnectDelaySeconds = value); }
    }

    private bool _restoreOutputDevice = true;
    public bool RestoreOutputDevice
    {
        get => _restoreOutputDevice;
        set
        {
            if (!Set(ref _restoreOutputDevice, value) || _refreshing) return;
            _service.Store.Update(s => s.RestoreOutputDevice = value);
            _service.SetRestoreOutputDevice(value);
        }
    }

    public string[] ThemeOptions { get; } = { "System", "Light", "Dark" };

    private string _themeName = "System";
    public string ThemeName
    {
        get => _themeName;
        set
        {
            if (!Set(ref _themeName, value) || _refreshing) return;
            var theme = Enum.TryParse<AppTheme>(value, out var parsed) ? parsed : AppTheme.System;
            _service.Store.Update(s => s.Theme = theme);
            ThemeManager.Apply(theme);
        }
    }

    private bool _notificationsEnabled = true;
    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set { if (!Set(ref _notificationsEnabled, value) || _refreshing) return; _service.Store.Update(s => s.NotificationsEnabled = value); }
    }

    private bool _loggingEnabled = true;
    public bool LoggingEnabled
    {
        get => _loggingEnabled;
        set
        {
            if (!Set(ref _loggingEnabled, value) || _refreshing) return;
            _service.Store.Update(s => s.LoggingEnabled = value);
            SettingsStatus = "Logging changes apply after restarting AudioBridge.";
        }
    }

    private string _settingsStatus = string.Empty;
    public string SettingsStatus { get => _settingsStatus; private set => Set(ref _settingsStatus, value); }

    // ------------------------------------------------------------------ commands

    public ICommand ConnectCommand => _connectCommand;
    public ICommand RetryCommand => _retryCommand;
    public ICommand OpenBluetoothCommand { get; }
    public ICommand ForgetCommand => _forgetCommand;
    public ICommand ResetSettingsCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }

    public AppViewModel(BridgeService service, ILogger log)
    {
        _service = service;
        _log = log;

        _connectCommand = new RelayCommand(_ =>
        {
            if (_service.IsPhoneConnected) _service.Disconnect();
            else if (SelectedDevice is { } device) _service.Connect(device.Id);
        }, _ => _service.IsEnabled && (_service.IsPhoneConnected || SelectedDevice is not null));

        _retryCommand = new RelayCommand(_ => _service.Retry());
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
            AppStateText = s.IsEnabled ? "Active" : "Disabled";
            IsPhoneConnected = s.IsPhoneConnected;
            PhoneStateText = s.IsPhoneConnected ? (s.ConnectedDeviceName ?? "Connected") : "Not connected";
            StatusMessage = s.StatusMessage ?? string.Empty;
            StatusBrushKey = s.Phase switch
            {
                BridgePhase.Connected => "ThemeStatusConnected",
                BridgePhase.Connecting or BridgePhase.Backoff => "ThemeStatusWarning",
                BridgePhase.GivingUp => "ThemeStatusError",
                _ => "ThemeStatusIdle",
            };
            ConnectButtonText = s.IsPhoneConnected ? "Disconnect" : "Connect";
            ShowRetry = s.Phase is BridgePhase.GivingUp or BridgePhase.ManualOff or BridgePhase.Backoff;

            SyncDevices(s);
            SyncOutputs(s);

            if (!IsWindowsVolumeSliderActive)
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

        _connectCommand.RaiseCanExecuteChanged();
        _forgetCommand.RaiseCanExecuteChanged();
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
        if (Set(ref _selectedOutputItem, item)) { /* binding updates the combo; no service call needed */ }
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