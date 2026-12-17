namespace AudioBridge.Core;

/// <summary>UI theme selection.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>
/// User settings for AudioBridge, persisted as JSON by <see cref="SettingsStore"/>.
///
/// Volume semantics (documented in docs/ARCHITECTURE.md):
///  - AndroidVolume : software gain applied to the bridged phone stream (0..1).
///  - WindowsVolume : the output device's Windows endpoint volume (0..1), read/written
///                    1:1 through IAudioEndpointVolume. It is the real Windows volume
///                    for the selected device and affects all audio played there.
///  - MasterVolume  : final trim applied to the bridged stream (combined with
///                    AndroidVolume before the limiter; the limiter is the last stage,
///                    so the output can never clip) (0..1).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Schema version. Bumped on breaking changes; handled by SettingsStore migration.</summary>
    public int Version { get; set; } = SettingsStore.CurrentVersion;

    // --- Startup ---
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }

    /// <summary>
    /// When true, AudioBridge opens the Windows Bluetooth settings page on startup so the
    /// user can pair a phone. Windows (not AudioBridge) controls classic Bluetooth
    /// discoverability - see docs/FEASIBILITY.md, section "Discoverability".
    /// </summary>
    public bool OpenBluetoothOnStartup { get; set; }

    // --- Connectivity ---
    public bool AutoReconnect { get; set; } = true;

    /// <summary>Base delay in seconds for the first reconnect attempt; doubles per failure up to 60 s.</summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

    // --- Output ---
    /// <summary>Stable ID of the selected render endpoint; null means "use the system default".</summary>
    public string? OutputDeviceId { get; set; }

    /// <summary>Re-render to the selected device automatically when it reappears.</summary>
    public bool RestoreOutputDevice { get; set; } = true;

    // --- Volumes (linear 0..1) ---
    public double AndroidVolume { get; set; } = 1.0;
    public double WindowsVolume { get; set; } = 1.0;
    public double MasterVolume { get; set; } = 1.0;

    // --- UI / behavior ---
    public AppTheme Theme { get; set; } = AppTheme.System;
    public bool NotificationsEnabled { get; set; } = true;
    public bool LoggingEnabled { get; set; } = true;

    /// <summary>
    /// Mute Windows' own playback session for the A2DP stream while AudioBridge bridges it,
    /// so the phone audio is not heard twice (raw + bridged). Best-effort; see AutoPlaybackSuppressor.
    /// </summary>
    public bool SuppressWindowsAutoPlayback { get; set; } = true;

    // --- Internal state (persisted, not shown in the settings UI) ---
    /// <summary>Last device the bridge connected to; used for automatic reconnection.</summary>
    public string? LastConnectedDeviceId { get; set; }
    public string? LastConnectedDeviceName { get; set; }
}