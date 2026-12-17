using System.IO;
using System.Text.Json;

namespace AudioBridge.Core;

/// <summary>
/// Loads, migrates, clamps and atomically persists <see cref="AppSettings"/> as JSON in
/// %LocalAppData%\AudioBridge\settings.json. Thread-safe. A corrupt or unreadable file
/// falls back to defaults instead of crashing.
/// </summary>
public sealed class SettingsStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly object _sync = new();

    public AppSettings Current { get; private set; }

    /// <summary>Raised after every successful save (before or after? - after the file is written).</summary>
    public event Action<AppSettings>? Changed;

    public SettingsStore(string? directory = null)
    {
        var dir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AudioBridge");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "settings.json");
        Current = Load();
    }

    public string FilePath => _filePath;

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings is not null)
                {
                    Migrate(settings);
                    return settings;
                }
            }
        }
        catch
        {
            // Corrupt settings must never prevent startup; fall through to defaults.
        }

        return new AppSettings();
    }

    private static void Migrate(AppSettings settings)
    {
        // Version 1 is the initial schema. Future migrations hook in here:
        // if (settings.Version < 2) { ...; settings.Version = 2; }
        settings.Version = CurrentVersion;
        Clamp(settings);
    }

    /// <summary>Enforces valid ranges so no bad value can ever reach the audio engine.</summary>
    public static void Clamp(AppSettings settings)
    {
        settings.AndroidVolume = Math.Clamp(settings.AndroidVolume, 0.0, 1.0);
        settings.WindowsVolume = Math.Clamp(settings.WindowsVolume, 0.0, 1.0);
        settings.MasterVolume = Math.Clamp(settings.MasterVolume, 0.0, 1.0);
        settings.ReconnectDelaySeconds = Math.Clamp(settings.ReconnectDelaySeconds, 1, 120);
        if (!Enum.IsDefined(typeof(AppTheme), settings.Theme))
            settings.Theme = AppTheme.System;
    }

    /// <summary>Applies a mutation and persists it atomically.</summary>
    public void Update(Action<AppSettings> mutate)
    {
        lock (_sync)
        {
            mutate(Current);
            Clamp(Current);
            SaveLocked();
        }

        Changed?.Invoke(Current);
    }

    public void Save()
    {
        lock (_sync)
        {
            SaveLocked();
        }
    }

    private void SaveLocked()
    {
        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, SerializerOptions));
        File.Move(tmp, _filePath, overwrite: true);
    }

    public void ResetToDefaults()
    {
        lock (_sync)
        {
            Current = new AppSettings();
            SaveLocked();
        }

        Changed?.Invoke(Current);
    }
}