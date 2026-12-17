using AudioBridge.Bluetooth;
using Xunit;

namespace AudioBridge.Tests;

public class ReconnectControllerTests
{
    /// <summary>Test harness: controller plus recorded phase/give-up/attempt events.</summary>
    private sealed class Harness
    {
        public ReconnectController Controller { get; } = new();
        public List<BridgePhase> Phases { get; } = new();
        public int GiveUpCount;
        public int AttemptCount;

        public Harness()
        {
            Controller.PhaseChanged += p => Phases.Add(p);
            Controller.GiveUp += _ => GiveUpCount++;
            Controller.AttemptRequested += () => AttemptCount++;
            Controller.SetBaseDelay(5);
        }
    }

    [Fact]
    public void BackoffDoublesAndGivesUpAfterMaxAttempts()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        c.OnOpened();

        c.OnClosedUnexpectedly(); // -> Backoff with 0 recorded failures
        Assert.Equal(BridgePhase.Backoff, c.Phase);
        Assert.Equal(5.0, c.NextRetryDelay.TotalSeconds);

        c.RecordFailure(); // 1
        Assert.Equal(5.0, c.NextRetryDelay.TotalSeconds);
        c.RecordFailure(); // 2
        Assert.Equal(10.0, c.NextRetryDelay.TotalSeconds);
        c.RecordFailure(); // 3
        Assert.Equal(20.0, c.NextRetryDelay.TotalSeconds);
        c.RecordFailure(); // 4
        Assert.Equal(40.0, c.NextRetryDelay.TotalSeconds);
        c.RecordFailure(); // 5 -> give up
        Assert.Equal(BridgePhase.GivingUp, c.Phase);
        Assert.Equal(1, h.GiveUpCount);
    }

    [Fact]
    public void BackoffIsCappedAt60Seconds()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        c.SetBaseDelay(60);
        c.OnClosedUnexpectedly();
        c.RecordFailure();
        Assert.Equal(60.0, c.NextRetryDelay.TotalSeconds);
    }

    [Fact]
    public void ManualDisconnectStopsAutomaticRetries()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        var attemptsAfterConnect = h.AttemptCount;

        c.UserDisconnect();
        Assert.Equal(BridgePhase.ManualOff, c.Phase);

        // Unexpected drops and failures must NOT schedule anything while manually off.
        c.OnClosedUnexpectedly();
        c.RecordFailure();
        Assert.Equal(BridgePhase.ManualOff, c.Phase);
        Assert.Equal(attemptsAfterConnect, h.AttemptCount); // no new attempt requests

        // ...until the user asks to reconnect.
        c.UserRetry();
        Assert.Equal(BridgePhase.Connecting, c.Phase);
        Assert.Equal(attemptsAfterConnect + 1, h.AttemptCount);
    }

    [Fact]
    public void UserRetryAfterGiveUpRestartsWithFreshBudget()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        for (var i = 0; i < ReconnectController.MaxAttempts; i++) c.RecordFailure();
        Assert.Equal(BridgePhase.GivingUp, c.Phase);

        c.UserRetry();
        Assert.Equal(BridgePhase.Connecting, c.Phase);
        Assert.Equal(0, c.ConsecutiveFailures);
    }

    [Fact]
    public void AdapterOffDefersAndAdapterOnRequestsAttempt()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);

        c.UserConnect("phone-1");
        var afterConnect = h.AttemptCount;

        c.SetAdapterAvailable(false); // radio off: no new request
        Assert.Equal(afterConnect, h.AttemptCount);
        Assert.False(c.AdapterAvailable);

        c.SetAdapterAvailable(true); // radio back: request a fresh attempt
        Assert.Equal(afterConnect + 1, h.AttemptCount);
        Assert.True(c.AdapterAvailable);
    }

    [Fact]
    public void SystemResumeRequestsAttemptWhenWanted()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        c.OnOpened();
        var before = h.AttemptCount;

        c.OnSystemResumed();
        Assert.Equal(BridgePhase.Connecting, c.Phase);
        Assert.Equal(before + 1, h.AttemptCount);
    }

    [Fact]
    public void OpenedResetsFailureBudget()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(true);
        c.UserConnect("phone-1");
        c.RecordFailure();
        c.RecordFailure();
        Assert.Equal(2, c.ConsecutiveFailures);

        c.OnOpened();
        Assert.Equal(0, c.ConsecutiveFailures);
        Assert.Equal(BridgePhase.Connected, c.Phase);
    }

    [Fact]
    public void DisabledIgnoresDropsAndFailures()
    {
        var h = new Harness();
        var c = h.Controller;
        c.SetEnabled(false);
        c.OnClosedUnexpectedly();
        c.RecordFailure();
        c.OnSystemResumed();
        Assert.Equal(BridgePhase.Disabled, c.Phase);
        Assert.Equal(0, h.AttemptCount);
    }
}