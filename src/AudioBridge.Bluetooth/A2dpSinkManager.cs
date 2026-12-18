using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace AudioBridge.Bluetooth;

/// <summary>A paired device that can host an A2DP audio playback connection (e.g. a phone).</summary>
public sealed record AudioDeviceInfo(string Id, string Name)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Bluetooth device" : Name;
}

/// <summary>
/// Manages the Windows A2DP sink through the public
/// <see cref="AudioPlaybackConnection"/> API (Windows 10 2004+).
///
/// Lifecycle per device: TryCreateFromId -> StartAsync (allows the phone to connect)
/// -> OpenAsync (negotiates A2DP and starts streaming) -> Dispose (releases the sink).
/// Codec negotiation and SBC/AAC/aptX decoding are handled entirely by the Windows
/// Bluetooth stack; AudioBridge never touches the radio directly.
/// </summary>
public sealed class A2dpSinkManager : IDisposable
{
    private readonly Dictionary<string, AudioPlaybackConnection> _connections = new();
    private readonly Dictionary<string, DeviceInformation> _deviceCache = new();
    private readonly object _sync = new();

    private DeviceWatcher? _watcher;

    /// <summary>Raised when a paired audio-capable device appears (pairing, adapter restart, phone in range).</summary>
    public event Action<AudioDeviceInfo>? DeviceAdded;

    /// <summary>Raised when a device disappears from the audio sink selector (unpaired, removed, adapter off).</summary>
    public event Action<string>? DeviceRemoved;

    /// <summary>Raised on every A2DP connection state change for a device.</summary>
    public event Action<string, AudioPlaybackConnectionState>? ConnectionStateChanged;

    /// <summary>Lists paired devices that support an audio playback connection (A2DP sink candidates).</summary>
    public async Task<IReadOnlyList<AudioDeviceInfo>> GetPairedAudioDevicesAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()).AsTask()
            .ConfigureAwait(false);

        var result = new List<AudioDeviceInfo>(devices.Count);
        foreach (var device in devices)
        {
            lock (_sync)
            {
                _deviceCache[device.Id] = device;
            }

            result.Add(new AudioDeviceInfo(device.Id, device.Name));
        }

        return result;
    }

    /// <summary>Starts watching for audio-capable devices appearing/ disappearing (event-driven, no polling).</summary>
    public void StartWatching()
    {
        lock (_sync)
        {
            if (_watcher is not null) return;

            var watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            watcher.Added += (_, info) =>
            {
                lock (_sync) _deviceCache[info.Id] = info;
                DeviceAdded?.Invoke(new AudioDeviceInfo(info.Id, info.Name));
            };
            watcher.Removed += (_, update) => DeviceRemoved?.Invoke(update.Id);
            _watcher = watcher;
            watcher.Start();
        }
    }

    public void StopWatching()
    {
        lock (_sync)
        {
            if (_watcher is null) return;
            var watcher = _watcher;
            _watcher = null;
            try { watcher.Stop(); } catch { /* watcher may already be stopped */ }
        }
    }

    /// <summary>
    /// Enables the A2DP sink for a device: tells Windows this app wants incoming audio from it.
    /// The phone can now connect from its own Bluetooth settings; audio flows only after OpenAsync.
    /// </summary>
    public async Task<bool> EnableAsync(string deviceId)
    {
        AudioPlaybackConnection connection;
        lock (_sync)
        {
            if (_connections.TryGetValue(deviceId, out var existing))
            {
                connection = existing;
            }
            else
            {
                var created = AudioPlaybackConnection.TryCreateFromId(deviceId);
                if (created is null) return false;

                var captured = created;
                captured.StateChanged += (_, _) =>
                {
                    try { ConnectionStateChanged?.Invoke(deviceId, captured.State); }
                    catch { /* never let a UI handler kill the manager */ }
                };

                _connections[deviceId] = created;
                connection = created;
            }
        }

        try
        {
            await connection.StartAsync().AsTask().ConfigureAwait(false);
            return true;
        }
        catch
        {
            // Device may be stale/off/unpaired; the caller logs and backs off.
            return false;
        }
    }

    /// <summary>
    /// Opens the A2DP connection so the phone's audio starts streaming to this PC.
    /// Returns false on failure or timeout (phone off, out of range, busy, ...).
    /// </summary>
    public async Task<bool> OpenAsync(string deviceId, TimeSpan timeout)
    {
        AudioPlaybackConnection? connection;
        lock (_sync)
        {
            if (!_connections.TryGetValue(deviceId, out connection)) return false;
        }

        var openTask = connection.OpenAsync().AsTask();
        var finished = await Task.WhenAny(openTask, Task.Delay(timeout)).ConfigureAwait(false);
        if (finished != openTask) return false;

        try
        {
            var result = await openTask.ConfigureAwait(false);
            return result.Status == AudioPlaybackConnectionOpenResultStatus.Success;
        }
        catch
        {
            return false;
        }
    }

    public AudioPlaybackConnectionState GetState(string deviceId)
    {
        lock (_sync)
        {
            return _connections.TryGetValue(deviceId, out var connection)
                ? connection.State
                : AudioPlaybackConnectionState.Closed;
        }
    }

    /// <summary>Releases the sink for a device (phone shows as disconnected). Safe to call repeatedly.</summary>
    public void Disconnect(string deviceId)
    {
        AudioPlaybackConnection? connection;
        lock (_sync)
        {
            if (!_connections.Remove(deviceId, out connection)) return;
        }

        try { connection.Dispose(); } catch { /* already disposed */ }
    }

    public void DisconnectAll()
    {
        string[] ids;
        lock (_sync) ids = _connections.Keys.ToArray();
        foreach (var id in ids) Disconnect(id);
    }

    /// <summary>
    /// Forgets a device: releases our sink and unpairs it on the PC side.
    /// The phone may still remember the PC and need to forget it too (documented).
    /// </summary>
    public async Task<bool> ForgetAsync(string deviceId)
    {
        Disconnect(deviceId);

        DeviceInformation? info;
        lock (_sync)
        {
            _deviceCache.TryGetValue(deviceId, out info);
        }

        info ??= (await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()).AsTask()
            .ConfigureAwait(false)).FirstOrDefault(d => d.Id == deviceId);

        if (info is null) return false;

        try
        {
            await info.Pairing.UnpairAsync().AsTask().ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        StopWatching();
        DisconnectAll();
        lock (_sync) _deviceCache.Clear();
    }
}