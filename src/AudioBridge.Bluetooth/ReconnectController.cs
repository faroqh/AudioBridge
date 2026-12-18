namespace AudioBridge.Bluetooth;

/// <summary>High-level states of the bridge connection lifecycle.</summary>
public enum BridgePhase
{
    /// <summary>AudioBridge disabled by the user (tray toggle). No connection attempts at all.</summary>
    Disabled,

    /// <summary>Enabled but nothing requested yet.</summary>
    Idle,

    /// <summary>A connect attempt is in flight or queued.</summary>
    Connecting,

    /// <summary>A2DP connection is open and audio may be streaming.</summary>
    Connected,

    /// <summary>The user manually disconnected. Stay quiet until the user asks to reconnect.</summary>
    ManualOff,

    /// <summary>An attempt failed or the link dropped unexpectedly; waiting out the backoff delay.</summary>
    Backoff,

    /// <summary>Too many consecutive failures; stopped retrying until the user presses Retry.</summary>
    GivingUp,
}

/// <summary>
/// Pure decision logic for reconnection behavior. No timers, no IO - the service layer
/// schedules attempts based on <see cref="Phase"/>, <see cref="NextRetryDelay"/> and
/// <see cref="AttemptRequested"/>, which makes the whole policy unit-testable.
///
/// Policy (matches the product spec):
///  - Unexpected drops, sleep/resume and adapter restarts trigger exponential backoff
///    (base delay, doubling, capped at 60 s).
///  - After <see cref="MaxAttempts"/> consecutive failures the controller gives up and
///    raises <see cref="GiveUp"/> once; the user can resume with <see cref="UserRetry"/>.
///  - Manual disconnect stops all automatic reconnecting until the user asks again.
///  - While the Bluetooth radio is off, attempts are deferred (see AdapterAvailable),
///    never overridden; when the radio returns, a wanted connection is retried.
/// </summary>
public sealed class ReconnectController
{
    public const int MaxAttempts = 5;
    public const int MaxBackoffSeconds = 60;

    private readonly object _sync = new();

    public BridgePhase Phase { get; private set; } = BridgePhase.Disabled;

    /// <summary>Consecutive failed attempts since the last success (or user action).</summary>
    public int ConsecutiveFailures { get; private set; }

    public string? TargetDeviceId { get; private set; }

    /// <summary>Base delay before the first retry; raised via <see cref="SetBaseDelay"/> from settings.</summary>
    public int BaseDelaySeconds { get; private set; } = 5;

    public bool AdapterAvailable { get; private set; } = true;

    private bool _userWantsConnection;

    public event Action<BridgePhase>? PhaseChanged;

    /// <summary>
    /// Raised whenever the service should start a connection attempt now
    /// (user connect/retry, system resume, adapter returned).
    /// </summary>
    public event Action? AttemptRequested;

    /// <summary>Raised once when the controller stops retrying after repeated failures.</summary>
    public event Action<string>? GiveUp;

    public void SetBaseDelay(int seconds)
    {
        lock (_sync) BaseDelaySeconds = Math.Clamp(seconds, 1, MaxBackoffSeconds);
    }

    /// <summary>Delay to wait before the next attempt while in <see cref="BridgePhase.Backoff"/>.</summary>
    public TimeSpan NextRetryDelay
    {
        get
        {
            lock (_sync)
            {
                if (Phase != BridgePhase.Backoff) return TimeSpan.Zero;
                var exponent = Math.Max(0, ConsecutiveFailures - 1);
                var seconds = Math.Min(MaxBackoffSeconds, BaseDelaySeconds * Math.Pow(2, exponent));
                return TimeSpan.FromSeconds(seconds);
            }
        }
    }

    /// <summary>User enabled AudioBridge (startup or tray toggle).</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_sync)
        {
            if (!enabled)
            {
                _userWantsConnection = false;
                SetPhaseLocked(BridgePhase.Disabled);
            }
            else if (Phase == BridgePhase.Disabled)
            {
                SetPhaseLocked(BridgePhase.Idle);
            }
        }
    }

    /// <summary>Points the controller at a refreshed device ID (stale-ID resolution).</summary>
    public void Retarget(string deviceId)
    {
        lock (_sync) TargetDeviceId = deviceId;
    }

    /// <summary>User pressed Connect (or tray Reconnect) for a specific device.</summary>
    public void UserConnect(string deviceId)
    {
        lock (_sync)
        {
            TargetDeviceId = deviceId;
            _userWantsConnection = true;
            ConsecutiveFailures = 0;
            SetPhaseLocked(BridgePhase.Connecting);
        }

        AttemptRequested?.Invoke();
    }

    /// <summary>User explicitly disconnected (from the app or tray). No automatic retries afterwards.</summary>
    public void UserDisconnect()
    {
        lock (_sync)
        {
            _userWantsConnection = false;
            ConsecutiveFailures = 0;
            SetPhaseLocked(BridgePhase.ManualOff);
        }
    }

    /// <summary>User pressed Retry after GivingUp/ManualOff/Backoff.</summary>
    public void UserRetry()
    {
        bool request;
        lock (_sync)
        {
            if (TargetDeviceId is null)
            {
                SetPhaseLocked(BridgePhase.Idle);
                request = false;
            }
            else
            {
                _userWantsConnection = true;
                ConsecutiveFailures = 0;
                if (Phase != BridgePhase.Connecting) SetPhaseLocked(BridgePhase.Connecting);
                request = true;
            }
        }

        if (request) AttemptRequested?.Invoke();
    }

    public void OnOpening()
    {
        lock (_sync) SetPhaseLocked(BridgePhase.Connecting);
    }

    public void OnOpened()
    {
        lock (_sync)
        {
            ConsecutiveFailures = 0;
            SetPhaseLocked(BridgePhase.Connected);
        }
    }

    /// <summary>The link dropped although the user wants to stay connected.</summary>
    public void OnClosedUnexpectedly()
    {
        lock (_sync)
        {
            if (!_userWantsConnection || Phase == BridgePhase.Disabled) return;
            ScheduleBackoffLocked();
        }
    }

    /// <summary>
    /// The service finished an attempt without success. Raises backoff or give-up.
    /// </summary>
    public void RecordFailure()
    {
        lock (_sync)
        {
            if (Phase == BridgePhase.Disabled || !_userWantsConnection) return;

            ConsecutiveFailures++;
            if (ConsecutiveFailures >= MaxAttempts)
            {
                SetPhaseLocked(BridgePhase.GivingUp);
                GiveUp?.Invoke(TargetDeviceId ?? string.Empty);
            }
            else
            {
                ScheduleBackoffLocked();
            }
        }
    }

    /// <summary>Windows resumed from sleep. If a connection was expected, try again promptly.</summary>
    public void OnSystemResumed()
    {
        bool request;
        lock (_sync)
        {
            if (!_userWantsConnection || Phase == BridgePhase.Disabled)
            {
                request = false;
            }
            else
            {
                // Connected may be stale (the link likely died during sleep); treat as a fresh attempt.
                ConsecutiveFailures = 0;
                if (Phase != BridgePhase.Connecting) SetPhaseLocked(BridgePhase.Connecting);
                request = true;
            }
        }

        if (request) AttemptRequested?.Invoke();
    }

    public void SetAdapterAvailable(bool available)
    {
        bool request;
        lock (_sync)
        {
            AdapterAvailable = available;
            request = false;

            // When the radio comes back and a connection is wanted, retry immediately -
            // even from GivingUp, because the failure context (radio off) is gone.
            if (available && _userWantsConnection &&
                Phase is not (BridgePhase.Connected or BridgePhase.Disabled))
            {
                if (Phase != BridgePhase.Connecting)
                {
                    ConsecutiveFailures = 0;
                    SetPhaseLocked(BridgePhase.Connecting);
                }

                request = true;
            }
        }

        if (request) AttemptRequested?.Invoke();
    }

    private void ScheduleBackoffLocked()
    {
        SetPhaseLocked(BridgePhase.Backoff);
    }

    private void SetPhaseLocked(BridgePhase phase)
    {
        if (Phase == phase) return;
        Phase = phase;
        PhaseChanged?.Invoke(phase);
    }
}