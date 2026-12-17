using Windows.Devices.Radios;

namespace AudioBridge.Bluetooth;

/// <summary>
/// Tracks the state of the system Bluetooth radio (on/off/disabled) through the public
/// Windows.Devices.Radios API. AudioBridge uses this to respect the user's choice:
/// when the radio is off, reconnection is paused instead of hammering the adapter.
/// If the Radio API is unavailable, the adapter is assumed available and other signals
/// (device watcher, connection states) drive behavior.
/// </summary>
public sealed class AdapterWatcher : IDisposable
{
    private Radio? _radio;

    /// <summary>True when we could determine the radio state (false = API unavailable, assume available).</summary>
    public bool Available { get; private set; }

    public RadioState State { get; private set; } = RadioState.Unknown;

    /// <summary>True when the radio is on and usable.</summary>
    public bool IsOn => Available ? State == RadioState.On : true;

    public event Action<RadioState>? AdapterStateChanged;

    public async Task StartAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync().AsTask().ConfigureAwait(false);
            _radio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (_radio is not null)
            {
                Available = true;
                State = _radio.State;
                _radio.StateChanged += OnRadioStateChanged;
            }
        }
        catch
        {
            Available = false;
            State = RadioState.Unknown;
        }
    }

    private void OnRadioStateChanged(Radio sender, object args)
    {
        State = sender.State;
        AdapterStateChanged?.Invoke(State);
    }

    /// <summary>
    /// Turns the system Bluetooth radio on or off via Windows.Devices.Radios.
    /// Returns false when no radio is available or Windows refuses the change;
    /// the StateChanged event keeps <see cref="State"/> in sync either way.
    /// </summary>
    public async Task<bool> SetRadioAsync(bool turnOn)
    {
        if (_radio is null) return false;
        try
        {
            // Radio control requires user permission (Windows may prompt once per session).
            var access = await Radio.RequestAccessAsync().AsTask().ConfigureAwait(false);
            if (access != RadioAccessStatus.Allowed) return false;

            var status = await _radio
                .SetStateAsync(turnOn ? RadioState.On : RadioState.Off)
                .AsTask().ConfigureAwait(false);
            if (status != RadioAccessStatus.Allowed) return false;

            State = turnOn ? RadioState.On : RadioState.Off;
            AdapterStateChanged?.Invoke(State);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_radio is not null)
        {
            try { _radio.StateChanged -= OnRadioStateChanged; } catch { /* radio gone */ }
            _radio = null;
        }
    }
}