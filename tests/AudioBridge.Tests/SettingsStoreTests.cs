using AudioBridge.Core;
using Xunit;

namespace AudioBridge.Tests;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir;

    public SettingsStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "AudioBridge.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [Fact]
    public void RoundTripPersistsValues()
    {
        var store = new SettingsStore(_dir);
        store.Update(s =>
        {
            s.AndroidVolume = 0.42;
            s.ReconnectDelaySeconds = 17;
            s.Theme = AppTheme.Dark;
            s.LastConnectedDeviceId = "device-1";
        });

        var reloaded = new SettingsStore(_dir);
        Assert.Equal(0.42, reloaded.Current.AndroidVolume, 5);
        Assert.Equal(17, reloaded.Current.ReconnectDelaySeconds);
        Assert.Equal(AppTheme.Dark, reloaded.Current.Theme);
        Assert.Equal("device-1", reloaded.Current.LastConnectedDeviceId);
    }

    [Fact]
    public void InvalidValuesAreClamped()
    {
        var store = new SettingsStore(_dir);
        store.Update(s =>
        {
            s.AndroidVolume = 5.0;
            s.MasterVolume = -3.0;
            s.ReconnectDelaySeconds = 0;
        });

        Assert.Equal(1.0, store.Current.AndroidVolume);
        Assert.Equal(0.0, store.Current.MasterVolume);
        Assert.Equal(1, store.Current.ReconnectDelaySeconds);
    }

    [Fact]
    public void CorruptFileFallsBackToDefaults()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{ this is not json");
        var store = new SettingsStore(_dir);
        Assert.Equal(1.0, store.Current.AndroidVolume); // default
        Assert.Equal(SettingsStore.CurrentVersion, store.Current.Version);
    }

    [Fact]
    public void ResetToDefaultsRestoresAndPersists()
    {
        var store = new SettingsStore(_dir);
        store.Update(s => s.AndroidVolume = 0.25);
        store.ResetToDefaults();

        Assert.Equal(1.0, store.Current.AndroidVolume);

        var reloaded = new SettingsStore(_dir);
        Assert.Equal(1.0, reloaded.Current.AndroidVolume);
    }

    [Fact]
    public void VersionIsStampedOnLoad()
    {
        // Simulate an old/unversioned file.
        File.WriteAllText(Path.Combine(_dir, "settings.json"),
            """{"Version":0,"AndroidVolume":0.5}""");
        var store = new SettingsStore(_dir);
        Assert.Equal(SettingsStore.CurrentVersion, store.Current.Version);
        Assert.Equal(0.5, store.Current.AndroidVolume, 5);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }
}

public class StartupManagerTests
{
    [Fact]
    public void EnableWritesCommandWithMinimizedFlag()
    {
        var store = new MemoryKeyValueStore();
        var startup = new StartupManager(store);

        startup.SetEnabled(true, @"C:\Program Files\AudioBridge\AudioBridge.exe", startMinimized: true);

        Assert.Equal("\"C:\\Program Files\\AudioBridge\\AudioBridge.exe\" --minimized", store.Get());
        Assert.True(startup.IsEnabled);
    }

    [Fact]
    public void DisableRemovesTheEntry()
    {
        var store = new MemoryKeyValueStore();
        var startup = new StartupManager(store);

        startup.SetEnabled(true, @"C:\AudioBridge.exe", startMinimized: false);
        startup.SetEnabled(false, @"C:\AudioBridge.exe", startMinimized: false);

        Assert.Null(store.Get());
        Assert.False(startup.IsEnabled);
    }
}