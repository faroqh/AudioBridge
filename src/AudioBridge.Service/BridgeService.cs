using System.Diagnostics;
using AudioBridge.Audio;
using AudioBridge.Audio.Interop;
using AudioBridge.Bluetooth;
using AudioBridge.Core;
using Windows.Devices.Radios;
using Windows.Media.Audio;

namespace AudioBridge.Service;

/// <summary>
/// The background bridge service. Owns the whole connection/audio lifecycle and exposes
/// an observable snapshot for the UI. Runs inside the tray application process: the
/// A2DP sink API (AudioPlaybackConnection) and WASAPI are per-user-session APIs, so a
/// separate Windows service (session 0) could not serve the user's audio - see
/// docs/ARCHITECTURE.md.
///
/// Threading: public methods may be called from any thread; state is guarded by locks and
/// UI updates are marshalled by the app layer.
/// </summary>
public sealed class BridgeService : IDisposable
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CaptureScanDelay = TimeSpan.FromMilliseconds(500);
    private static readonly int CaptureScanAttempts = 20; // ~10 s total

    private readonly SettingsStore _settings;
    private readonly ILogger _log;
    private readonly A2dpSinkManager _sink = new();
    private readonly AdapterWatcher _adapter = new();
    private readonly ReconnectController _controller = new();
    private readonly AudioEngine _engine;
    private readonly AutoPlaybackSuppressor _suppressor = new();
    private readonly StartupManager _startup;
    private readonly INotifier _notifier;
    private readonly NotificationDeduper _deduper = new();

    private readonly object _sync = new();
    private Timer? _retryTimer;
    private bool _attemptInProgress;
    private bool _captureRescanRunning;
    private bool _started;
    private bool _disposed;

    private IReadOnlyList<AudioDeviceInfo> _devices = Array.Empty<AudioDeviceInfo>();
    private string? _statusMessage;

    /// <summary>Raised whenever any observable state changed (UI refresh trigger).</summary>
    public event Action? StatusChanged;

    // ---------------------------------------------------------------- state snapshot

    public AppSettings Settings => _settings.Current;

    /// <summary>The settings store (updates, reset, persistence).</summary>
    public SettingsStore Store => _settings;
    public StartupManager Startup => _startup;
    public bool IsEnabled => _controller.Phase != BridgePhase.Disabled;
    public BridgePhase Phase => _controller.Phase;
    public string BluetoothState => _adapter.Available ? _adapter.State.ToString() : "Unknown";
    public bool IsPhoneConnected => _controller.Phase == BridgePhase.Connected;
    public string? ConnectedDeviceName { get; private set; }
    public IReadOnlyList<AudioDeviceInfo> Devices => _devices;
    public IReadOnlyList<OutputDeviceInfo> Outputs => _engine.ListOutputs();
    public OutputDeviceInfo? SelectedOutput => _engine.SelectedOutput;
    public double AndroidVolume => _engine.AndroidVolume;
    public double MasterVolume => _engine.MasterVolume;
    public double WindowsVolume => _engine.GetWindowsVolume();
    public string? StatusMessage => _statusMessage;
    public bool IsRendering => _engine.IsRendering;
    public bool IsPhoneAttached => _engine.IsPhoneAttached;
    public long UnderrunEpisodes => _engine.UnderrunEpisodes;
    public long CaptureOverflowDrops => _engine.CaptureOverflowDrops;
    public int PendingPhoneFrames => _engine.PendingPhoneFrames;
    public string? PhoneCaptureFormat => _engine.PhoneCaptureFormat;

    // ---------------------------------------------------------------- lifecycle

    public BridgeService(SettingsStore settings, ILogger log, INotifier? notifier = null, StartupManager? startup = null)
    {
        _settings = settings;
        _log = log;
        _notifier = notifier ?? NullNotifier.Instance;
        _startup = startup ?? new StartupManager();
        _engine = new AudioEngine(log.For("Audio"));

        _settings.Changed += _ => _controller.SetBaseDelay(_settings.Current.ReconnectDelaySeconds);
    }

    public async Task StartAsync()
    {
        lock (_sync)
        {
            if (_started) return;
            _started = true;
        }

        var s = _settings.Current;
        _controller.SetBaseDelay(s.ReconnectDelaySeconds);
        _engine.Initialize(s.OutputDeviceId, s.AndroidVolume, s.MasterVolume, s.RestoreOutputDevice);

        _sink.DeviceAdded += OnDeviceAdded;
        _sink.DeviceRemoved += OnDeviceRemoved;
        _sink.ConnectionStateChanged += OnConnectionStateChanged;
        _engine.StatusMessage += OnEngineStatus;
        _engine.OutputSelectionChanged += () => StatusChanged?.Invoke();
        _engine.PhoneCaptureStateChanged += OnPhoneCaptureStateChanged;
        _suppressor.StatusMessage += message => _log.Info(message);
        _controller.PhaseChanged += OnPhaseChanged;
        _controller.AttemptRequested += () => _ = AttemptConnectAsync();
        _controller.GiveUp += OnGiveUp;
        _adapter.AdapterStateChanged += OnAdapterStateChanged;

        _sink.StartWatching();
        await _adapter.StartAsync();
        _controller.SetAdapterAvailable(_adapter.IsOn);
        _controller.SetEnabled(true);

        _devices = await _sink.GetPairedAudioDevicesAsync();
        SetStatus(_devices.Count > 0
            ? $"Ready. {_devices.Count} paired audio device(s) available."
            : "Ready. Pair your phone in Windows Bluetooth settings, then connect it here.");

        // Automatic reconnection of the last device after an app restart.
        if (s.AutoReconnect && s.LastConnectedDeviceId is { Length: > 0 } lastId)
        {
            _log.Info($"Auto-reconnect enabled; requesting reconnect to last device {lastId}.");
            _controller.UserConnect(lastId);
        }

        _log.Info("AudioBridge service started.");
        StatusChanged?.Invoke();
    }

    /// <summary>Stops all bridging (connection, capture, suppression) but keeps the process alive.</summary>
    public void Stop()
    {
        if (!_started) return;
        _started = false;

        CancelRetry();
        var deviceId = _controller.TargetDeviceId;
        if (deviceId is not null) _sink.Disconnect(deviceId);
        _engine.DetachPhoneCapture();
        _suppressor.RestoreAll();
        _sink.StopWatching();
        ConnectedDeviceName = null;
        _log.Info("AudioBridge service stopped.");
        StatusChanged?.Invoke();
    }

    // ---------------------------------------------------------------- user actions

    /// <summary>Tray / window toggle: enable or disable AudioBridge without exiting.</summary>
    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            _controller.SetEnabled(true);
            SetStatus("AudioBridge enabled.");

            var target = _controller.TargetDeviceId ?? _settings.Current.LastConnectedDeviceId;
            if (_settings.Current.AutoReconnect && target is { Length: > 0 } id)
                _controller.UserConnect(id);
        }
        else
        {
            _controller.SetEnabled(false);
            CancelRetry();
            var deviceId = _controller.TargetDeviceId;
            if (deviceId is not null) _sink.Disconnect(deviceId);
            _engine.DetachPhoneCapture();
            _suppressor.RestoreAll();
            ConnectedDeviceName = null;
            SetStatus("AudioBridge disabled.");
        }

        StatusChanged?.Invoke();
    }

    /// <summary>User pressed Connect for a device.</summary>
    public void Connect(string deviceId)
    {
        if (!IsEnabled) _controller.SetEnabled(true);

        // Already connected to this exact device: nothing to do (avoids re-opening a live link).
        if (IsPhoneConnected && _controller.TargetDeviceId == deviceId) return;

        _controller.UserConnect(deviceId);
    }

    /// <summary>User pressed Disconnect. No automatic reconnecting afterwards.</summary>
    public void Disconnect()
    {
        var deviceId = _controller.TargetDeviceId;
        _controller.UserDisconnect();
        CancelRetry();
        if (deviceId is not null) _sink.Disconnect(deviceId);
        _engine.DetachPhoneCapture();
        _suppressor.RestoreAll();
        ConnectedDeviceName = null;
        SetStatus("Disconnected. AudioBridge will stay idle until you reconnect.");
        StatusChanged?.Invoke();
    }

    /// <summary>User pressed Retry after give-up / manual off / backoff.</summary>
    public void Retry()
    {
        _deduper.Reset();
        _controller.UserRetry();
        if (_controller.Phase == BridgePhase.Idle)
            SetStatus("Nothing to reconnect to yet - connect a device first.");
        StatusChanged?.Invoke();
    }

    public async Task RefreshDevicesAsync()
    {
        _devices = await _sink.GetPairedAudioDevicesAsync();
        StatusChanged?.Invoke();
    }

    /// <summary>Forgets a device: releases our sink and unpairs it on this PC.</summary>
    public async Task ForgetAsync(string deviceId)
    {
        if (_controller.TargetDeviceId == deviceId && IsPhoneConnected)
            Disconnect();

        var ok = await _sink.ForgetAsync(deviceId);
        _devices = await _sink.GetPairedAudioDevicesAsync();
        SetStatus(ok
            ? "Device forgotten on this PC. You may also need to forget the PC on the phone."
            : "Could not forget the device.");
        StatusChanged?.Invoke();
    }

    /// <summary>Selects the wired/USB output device (null = system default).</summary>
    public void SelectOutput(string? deviceId)
    {
        _engine.SelectOutput(deviceId);
        _settings.Update(s => s.OutputDeviceId = deviceId);
        StatusChanged?.Invoke();
    }

    public void SetAndroidVolume(double value)
    {
        _engine.SetAndroidVolume(value);
        _settings.Update(s => s.AndroidVolume = value);
        StatusChanged?.Invoke();
    }

    public void SetMasterVolume(double value)
    {
        _engine.SetMasterVolume(value);
        _settings.Update(s => s.MasterVolume = value);
        StatusChanged?.Invoke();
    }

    /// <summary>Sets the real Windows endpoint volume of the selected output device.</summary>
    public void SetWindowsVolume(double value)
    {
        _engine.SetWindowsVolume(value);
        _settings.Update(s => s.WindowsVolume = value);
        StatusChanged?.Invoke();
    }

    /// <summary>Enables/disables automatic restore of the selected output device when it reappears.</summary>
    public void SetRestoreOutputDevice(bool enabled) => _engine.RestoreOutputDevice = enabled;

    /// <summary>Applies theme-relevant settings; no-op here, kept for symmetry.</summary>
    /// <summary>True when the Windows Bluetooth radio is on.</summary>
    public bool IsRadioOn => _adapter.IsOn;

    /// <summary>
    /// Toggles the system Bluetooth radio (Windows.Devices.Radios) - the behavior
    /// requested for the main-window Bluetooth button. Turning the radio off
    /// disconnects everything Bluetooth; the reconnect controller defers attempts
    /// while the radio is off and retries when it returns.
    /// </summary>
    public async Task<bool> ToggleRadioAsync()
    {
        var targetOn = !_adapter.IsOn;
        var ok = await _adapter.SetRadioAsync(targetOn);
        _log.Info(ok
            ? $"Bluetooth radio toggled to {(targetOn ? "On" : "Off")}."
            : "Windows refused the Bluetooth radio toggle.");
        if (!ok)
            SetStatus("Windows refused to change the Bluetooth radio. Open Bluetooth settings and toggle it there.");
        StatusChanged?.Invoke();
        return ok;
    }

    public void OpenBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("Could not open Windows Bluetooth settings.", ex);
            SetStatus("Could not open Windows Bluetooth settings.");
        }
    }

    /// <summary>Builds the diagnostic report shown/copied by the user. Purely local.</summary>
    public string BuildDiagnostics()
    {
        var endpoints = _engine.ListOutputs()
            .Select(o => $"[RENDER ] {o.DisplayName}{(o.IsDefault ? " (default)" : "")}");

        var capture = _engine.FindA2dpCaptureDevice();
        if (capture is not null)
        {
            endpoints = endpoints.Append($"[CAPTURE] {OutputDeviceRegistry.GetFriendlyName(capture)} (A2DP sink)");
        }

        var extra =
            $"Rendering: {_engine.IsRendering}, phone attached: {_engine.IsPhoneAttached}\n" +
            $"Capture format: {_engine.PhoneCaptureFormat ?? "-"}\n" +
            $"Underrun episodes: {_engine.UnderrunEpisodes}, capture overflow drops: {_engine.CaptureOverflowDrops}, " +
            $"pending frames: {_engine.PendingPhoneFrames}\n" +
            $"Reconnect attempts in a row: {_controller.ConsecutiveFailures}, phase: {_controller.Phase}";

        return DiagnosticsReport.Build(
            _settings.Current,
            $"Radio state: {BluetoothState} (watcher {(_adapter.Available ? "available" : "unavailable")})",
            $"Phase: {_controller.Phase}, connected device: {ConnectedDeviceName ?? "-"}",
            $"Output: {SelectedOutput?.DisplayName ?? "-"}",
            endpoints,
            FileLogger.Tail(),
            extra);
    }

    // ---------------------------------------------------------------- power events

    public void OnSuspend()
    {
        _log.Info("System suspending; pausing reconnection timer.");
        CancelRetry();
    }

    public void OnResume()
    {
        _log.Info("System resumed.");
        if (!IsEnabled) return;
        if (_settings.Current.AutoReconnect && _controller.TargetDeviceId is { Length: > 0 })
        {
            // The A2DP link usually dies during sleep; give the stack a moment, then reconnect.
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                _controller.OnSystemResumed();
            });
        }
    }

    // ---------------------------------------------------------------- connection engine

    private async Task AttemptConnectAsync()
    {
        lock (_sync)
        {
            if (_attemptInProgress || !_started) return;
            _attemptInProgress = true;
        }

        IMMDevice? suppressDevice = null;
        IReadOnlyList<AudioSessionInfo> beforeSessions = Array.Empty<AudioSessionInfo>();

        try
        {
            var deviceId = _controller.TargetDeviceId;
            if (deviceId is null) return;

            if (!_adapter.IsOn)
            {
                // Respect the user's radio choice; the adapter-available event retries later.
                _log.Info("Connect attempt deferred: Bluetooth radio is off.");
                return;
            }

            // The stored device ID can go stale across Bluetooth stack restarts (the
            // BTHENUM instance suffix changes). Re-resolve it against the current list.
            var resolvedId = ResolveCurrentId(deviceId);
            if (resolvedId is not null && resolvedId != deviceId)
            {
                _log.Info("Refreshed stale device ID before reconnecting.");
                deviceId = resolvedId;
                _controller.Retarget(deviceId);
            }

            _controller.OnOpening();
            var name = _devices.FirstOrDefault(d => d.Id == deviceId)?.DisplayName ?? deviceId;
            _log.Info($"Connecting to {name} ...");

            if (!await _sink.EnableAsync(deviceId))
            {
                _log.Warn($"EnableAsync failed for {name}.");
                SetStatus($"Could not enable the audio sink for {name}. Is the phone paired and in range?");
                _controller.RecordFailure();
                return;
            }

            if (_settings.Current.SuppressWindowsAutoPlayback)
            {
                suppressDevice = _engine.AcquireCurrentOutputDevice();
                if (suppressDevice is not null)
                    beforeSessions = _suppressor.SnapshotSessions(suppressDevice);
            }

            var opened = await _sink.OpenAsync(deviceId, OpenTimeout);
            if (!opened)
            {
                _log.Warn($"OpenAsync failed or timed out for {name}.");
                SetStatus($"Connection to {name} failed or timed out. The phone may be off, out of range or busy.");
                _controller.RecordFailure();
                ReleaseCom(suppressDevice);
                return;
            }

            _controller.OnOpened();
            ConnectedDeviceName = name;
            _settings.Update(s =>
            {
                s.LastConnectedDeviceId = deviceId;
                s.LastConnectedDeviceName = name;
            });

            SetStatus($"Connected to {name}. Audio played on the phone is now bridged to your output.");
            _log.Info($"Connected to {name}.");
            NotifyOnce("connected", "AudioBridge", $"Connected to {name}.");
            StatusChanged?.Invoke();

            _ = AttachCaptureWithRetryAsync(suppressDevice, beforeSessions);
            suppressDevice = null; // ownership transferred
        }
        catch (Exception ex)
        {
            _log.Error("Connection attempt crashed.", ex);
            _controller.RecordFailure();
            ReleaseCom(suppressDevice);
        }
        finally
        {
            lock (_sync) _attemptInProgress = false;
        }
    }

    /// <summary>
    /// Resolves a stored device ID against the current device list: exact match first,
    /// then the stable VID/PID prefix (everything before the dynamic BTHENUM instance
    /// suffix), then the last connected device name. Null = not currently present.
    /// </summary>
    private string? ResolveCurrentId(string storedId)
    {
        var exact = _devices.FirstOrDefault(d => d.Id == storedId);
        if (exact is not null) return exact.Id;

        var pidIndex = storedId.IndexOf("PID&", StringComparison.Ordinal);
        if (pidIndex >= 0)
        {
            var hash = storedId.IndexOf('#', pidIndex);
            if (hash > 0)
            {
                var prefix = storedId[..(hash + 1)];
                var match = _devices.FirstOrDefault(d =>
                    d.Id.StartsWith(prefix, StringComparison.Ordinal));
                if (match is not null) return match.Id;
            }
        }

        var byName = _settings.Current.LastConnectedDeviceName;
        if (!string.IsNullOrWhiteSpace(byName))
        {
            var named = _devices.FirstOrDefault(d =>
                string.Equals(d.DisplayName, byName, StringComparison.OrdinalIgnoreCase));
            if (named is not null) return named.Id;
        }

        return null;
    }

    private async Task AttachCaptureWithRetryAsync(IMMDevice? suppressDevice,
        IReadOnlyList<AudioSessionInfo> beforeSessions)
    {
        try
        {
            var attached = false;
            for (var i = 0; i < CaptureScanAttempts && !attached; i++)
            {
                await Task.Delay(CaptureScanDelay);
                if (!IsPhoneConnected) break;
                attached = _engine.AttachPhoneCapture();
            }

            if (!attached)
            {
                _log.Warn("The A2DP sink capture endpoint did not appear within ~10 s after connecting.");
                SetStatus("Connected, but the audio sink endpoint did not appear. Try Reconnect from the tray menu.");
                NotifyOnce("no-endpoint", "AudioBridge",
                    "Connected, but no audio endpoint appeared. Use Reconnect to try again.");
                return;
            }

            _log.Info($"Phone capture attached: {_engine.PhoneCaptureFormat}");

            // Give Windows a moment to create its own playback session for the stream,
            // then mute it so the phone audio is not heard twice (raw + bridged).
            if (suppressDevice is not null && _settings.Current.SuppressWindowsAutoPlayback)
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5));
                if (IsPhoneConnected)
                    _suppressor.SuppressNewSessions(suppressDevice, beforeSessions);
            }

            ReleaseCom(suppressDevice);
        }
        catch (Exception ex)
        {
            _log.Error("Capture attach failed.", ex);
            ReleaseCom(suppressDevice);
        }
        finally
        {
            StatusChanged?.Invoke();
        }
    }

    // ---------------------------------------------------------------- event handlers

    private void OnPhaseChanged(BridgePhase phase)
    {
        _log.Info($"Phase -> {phase}");
        switch (phase)
        {
            case BridgePhase.Backoff:
                ScheduleRetry();
                break;

            case BridgePhase.Connected:
            case BridgePhase.GivingUp:
            case BridgePhase.ManualOff:
            case BridgePhase.Disabled:
            case BridgePhase.Idle:
                CancelRetry();
                break;

            case BridgePhase.Connecting:
                // Attempts are triggered by AttemptRequested / the backoff timer, not by
                // phase transitions, to avoid duplicate attempts.
                break;
        }

        StatusChanged?.Invoke();
    }

    private void ScheduleRetry()
    {
        CancelRetry();
        var delay = _controller.NextRetryDelay;
        var attempt = Math.Min(_controller.ConsecutiveFailures + 1, ReconnectController.MaxAttempts);
        _log.Info($"Reconnect scheduled in {delay.TotalSeconds:F0} s (attempt {attempt}/{ReconnectController.MaxAttempts}).");
        SetStatus($"Connection lost or failed. Reconnecting in {delay.TotalSeconds:F0} s (attempt {attempt}/{ReconnectController.MaxAttempts})...");

        _retryTimer = new Timer(_ => _ = AttemptConnectAsync(), null, delay, Timeout.InfiniteTimeSpan);
    }

    private void CancelRetry()
    {
        _retryTimer?.Dispose();
        _retryTimer = null;
    }

    private void OnGiveUp(string deviceId)
    {
        SetStatus("Too many connection attempts failed. Stopped retrying - use Reconnect to try again.");
        NotifyOnce("giveup", "AudioBridge",
            "Could not connect after several attempts. Use Reconnect (tray menu or window) to try again.");
    }

    private void OnAdapterStateChanged(RadioState state)
    {
        _log.Info($"Bluetooth radio state: {state}");
        _controller.SetAdapterAvailable(state == RadioState.On);
        StatusChanged?.Invoke();
    }

    private void OnConnectionStateChanged(string deviceId, AudioPlaybackConnectionState state)
    {
        _log.Info($"A2DP state for {deviceId}: {state}");

        if (_controller.TargetDeviceId != deviceId)
        {
            StatusChanged?.Invoke();
            return;
        }

        if (state == AudioPlaybackConnectionState.Opened)
        {
            // The phone may have connected on its own; accept it.
            if (_controller.Phase != BridgePhase.Connected)
            {
                _controller.OnOpened();
                ConnectedDeviceName ??= _devices.FirstOrDefault(d => d.Id == deviceId)?.DisplayName;
                _ = AttachCaptureWithRetryAsync(null, Array.Empty<AudioSessionInfo>());
            }
        }
        else if (_controller.Phase == BridgePhase.Connected)
        {
            // The link dropped unexpectedly while we want to stay connected.
            _log.Warn("A2DP link dropped unexpectedly.");
            _controller.OnClosedUnexpectedly();
            _engine.DetachPhoneCapture();
            _suppressor.RestoreAll();
            ConnectedDeviceName = null;
            NotifyOnce("dropped", "AudioBridge", "The Bluetooth connection dropped. Reconnecting...");
        }

        StatusChanged?.Invoke();
    }

    private void OnDeviceAdded(AudioDeviceInfo device)
    {
        lock (_sync)
        {
            if (!_devices.Any(d => d.Id == device.Id))
                _devices = _devices.Append(device).ToList();
        }

        _log.Info($"Audio-capable device appeared: {device.DisplayName}");
        SetStatus($"Paired audio device detected: {device.DisplayName}.");
        StatusChanged?.Invoke();
    }

    private void OnDeviceRemoved(string deviceId)
    {
        lock (_sync) _devices = _devices.Where(d => d.Id != deviceId).ToList();
        _log.Info($"Audio-capable device removed: {deviceId}");

        if (_controller.TargetDeviceId == deviceId && IsPhoneConnected)
        {
            _engine.DetachPhoneCapture();
            _suppressor.RestoreAll();
            ConnectedDeviceName = null;
            _controller.OnClosedUnexpectedly();
        }

        StatusChanged?.Invoke();
    }

    private void OnPhoneCaptureStateChanged()
    {
        StatusChanged?.Invoke();

        // Capture vanished unexpectedly (endpoint glitch) while still connected: re-scan.
        if (IsPhoneConnected && !_engine.IsPhoneAttached && !_captureRescanRunning)
        {
            _captureRescanRunning = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await AttachCaptureWithRetryAsync(null, Array.Empty<AudioSessionInfo>());
                }
                finally
                {
                    _captureRescanRunning = false;
                }
            });
        }
    }

    private void OnEngineStatus(string message)
    {
        _log.Info($"[Audio] {message}");
        SetStatus(message);

        // Notify once per distinct message (spec: single notification for fallback/repeated failure).
        if (message.Contains("fall", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("lost", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("disconnected", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Could not", StringComparison.OrdinalIgnoreCase))
        {
            NotifyOnce("audio:" + message, "AudioBridge", message);
        }
    }

    // ---------------------------------------------------------------- helpers

    private void SetStatus(string message)
    {
        _statusMessage = message;
        StatusChanged?.Invoke();
    }

    private static void ReleaseCom(object? comObject)
    {
        try
        {
            if (comObject is not null) System.Runtime.InteropServices.Marshal.ReleaseComObject(comObject);
        }
        catch
        {
            // Already released.
        }
    }

    private void NotifyOnce(string key, string title, string message)
    {
        if (!_settings.Current.NotificationsEnabled) return;
        if (!_deduper.ShouldNotify(key)) return;
        _notifier.Notify(title, message);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Stop();

        _sink.DeviceAdded -= OnDeviceAdded;
        _sink.DeviceRemoved -= OnDeviceRemoved;
        _sink.ConnectionStateChanged -= OnConnectionStateChanged;
        _controller.PhaseChanged -= OnPhaseChanged;
        _controller.GiveUp -= OnGiveUp;
        _adapter.AdapterStateChanged -= OnAdapterStateChanged;

        _engine.Dispose();
        _sink.Dispose();
        _adapter.Dispose();
        _suppressor.Dispose();

        _log.Info("AudioBridge service disposed.");
        GC.SuppressFinalize(this);
    }
}