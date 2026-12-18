using Microsoft.Win32;

namespace AudioBridge.Core;

/// <summary>Abstraction over a single key/value slot so tests can run without touching the registry.</summary>
public interface IKeyValueStore
{
    string? Get();
    void Set(string value);
    void Delete();
}

/// <summary>In-memory store used by unit tests.</summary>
public sealed class MemoryKeyValueStore : IKeyValueStore
{
    private string? _value;
    public string? Get() => _value;
    public void Set(string value) => _value = value;
    public void Delete() => _value = null;
}

/// <summary>
/// "Start with Windows" registration via the per-user Run key
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run. Per-user: no elevation required.
/// </summary>
public sealed class RegistryKeyValueStore : IKeyValueStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;

    /// <summary>Creates a per-user Run entry store. Apps pass their own value name so the
    /// classic AudioBridge and AudioBridge Nova never overwrite each other's autostart.</summary>
    public RegistryKeyValueStore(string valueName = "AudioBridge") => _valueName = valueName;

    public string? Get()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(_valueName) as string;
    }

    public void Set(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key?.SetValue(_valueName, value, RegistryValueKind.String);
    }

    public void Delete()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(_valueName, throwOnMissingValue: false);
    }
}

/// <summary>Enables/disables/queries autostart of AudioBridge.exe.</summary>
public sealed class StartupManager
{
    private readonly IKeyValueStore _store;

    public StartupManager(IKeyValueStore? store = null) => _store = store ?? new RegistryKeyValueStore();

    public bool IsEnabled => _store.Get() is not null;

    public void SetEnabled(bool enabled, string executablePath, bool startMinimized)
    {
        if (enabled)
        {
            var command = $"\"{executablePath}\"";
            if (startMinimized) command += " --minimized";
            _store.Set(command);
        }
        else
        {
            _store.Delete();
        }
    }
}