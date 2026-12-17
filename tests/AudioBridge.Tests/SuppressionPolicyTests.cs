using AudioBridge.Audio;
using Xunit;

namespace AudioBridge.Tests;

public class SuppressionPolicyTests
{
    [Fact]
    public void SelectNewPicksOnlyUnseenSessions()
    {
        var before = new[]
        {
            new AudioSessionInfo("session-a", 1000, "spotify", "Spotify"),
            new AudioSessionInfo("session-b", 2000, "chrome", "Chrome"),
        };
        var after = new[]
        {
            new AudioSessionInfo("session-a", 1000, "spotify", "Spotify"),
            new AudioSessionInfo("session-b", 2000, "chrome", "Chrome"),
            new AudioSessionInfo("session-c", 4242, "BluetoothUserService", "Bluetooth Audio"),
        };

        var added = SuppressionPolicy.SelectNew(before, after);
        var single = Assert.Single(added);
        Assert.Equal("session-c", single.SessionId);
    }

    [Fact]
    public void SelectNewMatchesByProcessAndDisplayNameWhenIdsVary()
    {
        var before = new[] { new AudioSessionInfo("x1", 700, "vlc", "VLC") };
        var after = new[] { new AudioSessionInfo("y2", 700, "vlc", "VLC") };
        Assert.Empty(SuppressionPolicy.SelectNew(before, after));
    }

    [Fact]
    public void SystemAndBluetoothSessionsAreSuppressed()
    {
        Assert.True(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 4, "System", "System Sounds")));
        Assert.True(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 0, "system", "")));
        Assert.True(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 9000, "BluetoothUserService", "Audio")));
        Assert.True(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 9001, "svchost", "Bluetooth A2DP")));
        Assert.True(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 9002, "something", "Bluetooth Device Audio")));
    }

    [Fact]
    public void UserApplicationsAreNeverSuppressed()
    {
        Assert.False(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 1234, "notepad", "Notepad")));
        Assert.False(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 5678, "chrome", "Chrome")));
        Assert.False(SuppressionPolicy.ShouldSuppress(new AudioSessionInfo("s", 9999, "spotify", "Spotify")));
    }
}