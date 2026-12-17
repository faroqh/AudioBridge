using System.Runtime.InteropServices;
using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio;

/// <summary>A render (playback) endpoint AudioBridge can route the bridge to.</summary>
public sealed record OutputDeviceInfo(string Id, string Name, bool IsDefault)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Output device" : Name;
}

/// <summary>
/// Enumerates active audio endpoints through raw Core Audio COM (no NAudio) and watches
/// for changes (plug/unplug, default switches) via a lightweight 2 s snapshot diff.
/// </summary>
public sealed class OutputDeviceRegistry : IDisposable
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

    private static readonly PropertyKey PKEY_Device_FriendlyName = new()
    {
        FmtId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        Pid = 14,
    };

    private static readonly PropertyKey PKEY_Device_DeviceDesc = new()
    {
        FmtId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        Pid = 2,
    };

    private readonly IMMDeviceEnumerator _enumerator = NativeCom.CreateMMDeviceEnumerator();
    private readonly object _sync = new();

    private Timer? _pollTimer;
    private IReadOnlyList<OutputDeviceInfo> _last = Array.Empty<OutputDeviceInfo>();
    private string? _lastDefaultId;
    private bool _disposed;

    /// <summary>Raised when the set of active render endpoints changed.</summary>
    public event Action? DevicesChanged;

    /// <summary>Raised when the system default render device changed (null = unknown).</summary>
    public event Action<string?>? DefaultChanged;

    public void StartPolling(TimeSpan? interval = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var period = interval ?? DefaultPollInterval;
        _pollTimer?.Dispose();
        _pollTimer = new Timer(_ =>
        {
            try { Poll(); }
            catch { /* polling must never throw */ }
        }, null, period, period);
        Poll();
    }

    public void StopPolling()
    {
        _pollTimer?.Dispose();
        _pollTimer = null;
    }

    private void Poll()
    {
        var current = Snapshot();
        var currentDefault = GetDefaultId();

        bool listChanged;
        bool defaultChanged;
        lock (_sync)
        {
            listChanged = !current.Select(d => d.Id).SequenceEqual(_last.Select(d => d.Id));
            defaultChanged = currentDefault != _lastDefaultId;
            _last = current;
            _lastDefaultId = currentDefault;
        }

        if (!listChanged && !defaultChanged) return;

        if (listChanged) DevicesChanged?.Invoke();
        if (defaultChanged) DefaultChanged?.Invoke(currentDefault);
    }

    /// <summary>Snapshot of all active render endpoints (default device flagged).</summary>
    public IReadOnlyList<OutputDeviceInfo> Snapshot()
    {
        var defaultId = GetDefaultId();
        return Enumerate(CoreAudioConstants.DataFlowRender)
            .Select(d => d.Id == defaultId ? d with { IsDefault = true } : d)
            .ToList();
    }

    /// <summary>Lists active capture endpoints as (id, name) tuples. Used to find "... A2DP SNK" endpoints.</summary>
    public IReadOnlyList<(string Id, string Name)> ScanCaptureEndpoints() =>
        Enumerate(CoreAudioConstants.DataFlowCapture).Select(d => (d.Id, d.Name)).ToList();

    /// <summary>Lists capture endpoints in ANY state (1=active, 2=disabled, 4=not present). Diagnostic.</summary>
    public IReadOnlyList<(string Id, string Name, uint State)> ScanCaptureEndpointsAllStates()
    {
        var list = new List<(string Id, string Name, uint State)>();
        const uint allStates = 0x7; // ACTIVE | DISABLED | NOTPRESENT
        if (_enumerator.EnumAudioEndpoints(CoreAudioConstants.DataFlowCapture, allStates, out var collection) != 0)
            return list;

        try
        {
            collection.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (collection.Item((uint)i, out var device) != 0) continue;
                try
                {
                    device.GetId(out var id);
                    device.GetState(out var state);
                    var name = GetFriendlyName(device);
                    if (!string.IsNullOrEmpty(id)) list.Add((id, name, state));
                }
                finally
                {
                    TryRelease(device);
                }
            }
        }
        catch
        {
            // Best effort.
        }
        finally
        {
            TryRelease(collection);
        }

        return list;
    }

    private List<OutputDeviceInfo> Enumerate(uint dataFlow)
    {
        var list = new List<OutputDeviceInfo>();
        if (_enumerator.EnumAudioEndpoints(dataFlow, CoreAudioConstants.DeviceStateActive, out var collection) != 0)
            return list;

        try
        {
            collection.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (collection.Item((uint)i, out var device) != 0) continue;
                try
                {
                    device.GetId(out var id);
                    var name = GetFriendlyName(device);
                    if (!string.IsNullOrEmpty(id))
                        list.Add(new OutputDeviceInfo(id, name, false));
                }
                finally
                {
                    TryRelease(device);
                }
            }
        }
        catch
        {
            // Best-effort enumeration.
        }
        finally
        {
            TryRelease(collection);
        }

        return list;
    }

    private string? GetDefaultId()
    {
        try
        {
            if (_enumerator.GetDefaultAudioEndpoint(CoreAudioConstants.DataFlowRender,
                    CoreAudioConstants.RoleMultimedia, out var device) != 0)
                return null;

            try
            {
                device.GetId(out var id);
                return id;
            }
            finally
            {
                TryRelease(device);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Acquires a render device by ID (or the system default when <paramref name="id"/> is
    /// null/unknown). The returned COM reference stays alive until released by the GC;
    /// callers may treat it as owned.
    /// </summary>
    public IMMDevice? AcquireDevice(string? id)
    {
        try
        {
            if (string.IsNullOrEmpty(id))
            {
                return _enumerator.GetDefaultAudioEndpoint(CoreAudioConstants.DataFlowRender,
                    CoreAudioConstants.RoleMultimedia, out var defaultDevice) == 0 ? defaultDevice : null;
            }

            return _enumerator.GetDevice(id, out var deviceById) == 0 ? deviceById : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Acquires a capture endpoint by ID.</summary>
    public IMMDevice? AcquireCaptureDevice(string id)
    {
        try { return _enumerator.GetDevice(id, out var device) == 0 ? device : null; }
        catch { return null; }
    }

    /// <summary>Reads the friendly name of a device from its property store.</summary>
    public static string GetFriendlyName(IMMDevice device)
    {
        try
        {
            device.OpenPropertyStore(CoreAudioConstants.StgmRead, out var store);
            try
            {
                if (TryGetStoreString(store, PKEY_Device_FriendlyName, out var name) && !string.IsNullOrWhiteSpace(name))
                    return name;
                if (TryGetStoreString(store, PKEY_Device_DeviceDesc, out var desc) && !string.IsNullOrWhiteSpace(desc))
                    return desc;
            }
            finally
            {
                TryRelease(store);
            }
        }
        catch
        {
            // Fall through to the generic name.
        }

        return "Audio device";
    }

    private static bool TryGetStoreString(IPropertyStore store, PropertyKey key, out string value)
    {
        value = string.Empty;
        try
        {
            var propertyKey = key;
            if (store.GetValue(ref propertyKey, out var variant) != 0) return false;
            if (variant.VT == 31) // VT_LPWSTR - owned by the store; copy and move on.
            {
                var pointer = new IntPtr(variant.Union);
                if (pointer != IntPtr.Zero)
                {
                    value = Marshal.PtrToStringUni(pointer) ?? string.Empty;
                    return value.Length > 0;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void TryRelease(object? comObject)
    {
        try
        {
            if (comObject is not null) Marshal.ReleaseComObject(comObject);
        }
        catch
        {
            // Already released.
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        StopPolling();
        GC.SuppressFinalize(this);
    }
}