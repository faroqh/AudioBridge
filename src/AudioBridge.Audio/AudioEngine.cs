using System.Runtime.InteropServices;
using AudioBridge.Audio.Dsp;
using AudioBridge.Audio.Interop;
using AudioBridge.Core;

namespace AudioBridge.Audio;

/// <summary>
/// Orchestrates the audio side of the bridge:
///  - output device selection with safe fallback and automatic restore,
///  - attachment/detachment of the A2DP sink ("... A2DP SNK") capture,
///  - the render pipeline: phone frames -> Android gain -> master gain -> limiter ->
///    device encoding, written by <see cref="WasapiRenderEngine"/>,
///  - endpoint ("Windows") volume read/write for the selected device.
///
/// Threading: selection/state changes happen on caller threads under <see cref="_sync"/>;
/// the render thread only touches its own scratch buffers and the thread-safe ring buffer.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private readonly ILogger _log;
    private readonly OutputDeviceRegistry _registry = new();
    private readonly WasapiRenderEngine _render = new();
    private readonly PhoneAudioSource _phone = new();
    private readonly EndpointVolumeControl _endpointVolume = new();
    private readonly object _sync = new();

    private IMMDevice? _outputDevice; // owned until the next switch
    private WaveFormatEx _outputFormat;
    private SampleLimiter? _limiter;
    private float[] _mixScratch = Array.Empty<float>();
    private string? _preferredDeviceId;
    private double _androidVolume = 1.0;
    private double _masterVolume = 1.0;
    private bool _underflowEpisode;
    private long _underrunEpisodes;
    private bool _disposed;

    /// <summary>User-visible status updates (the service de-duplicates notifications).</summary>
    public event Action<string>? StatusMessage;

    /// <summary>Raised whenever the active output device changes.</summary>
    public event Action? OutputSelectionChanged;

    /// <summary>Raised when phone capture state changes (attached / detached / lost).</summary>
    public event Action? PhoneCaptureStateChanged;

    /// <summary>When true, the selected device is restored automatically if it reappears.</summary>
    public bool RestoreOutputDevice { get; set; } = true;

    public double AndroidVolume { get { lock (_sync) return _androidVolume; } }
    public double MasterVolume { get { lock (_sync) return _masterVolume; } }
    public OutputDeviceInfo? SelectedOutput { get; private set; }
    public bool IsRendering => _render.IsRunning;
    public bool IsPhoneAttached => _phone.IsAttached;
    public long UnderrunEpisodes => Interlocked.Read(ref _underrunEpisodes);
    public long CaptureOverflowDrops => _phone.OverflowDrops;
    public int PendingPhoneFrames => _phone.PendingFrames;
    public string? PhoneCaptureFormat => _phone.CaptureFormatDescription;

    public AudioEngine(ILogger log)
    {
        _log = log;
        _render.OutputLost += OnOutputLost;
        _phone.StatusMessage += message => _log.Info(message);
        _phone.CaptureStopped += OnPhoneCaptureStopped;
    }

    /// <summary>Initializes selection/polling. Call once before using the engine.</summary>
    public void Initialize(string? preferredDeviceId, double androidVolume, double masterVolume, bool restoreOutput)
    {
        _preferredDeviceId = preferredDeviceId;
        _androidVolume = Math.Clamp(androidVolume, 0.0, 1.0);
        _masterVolume = Math.Clamp(masterVolume, 0.0, 1.0);
        RestoreOutputDevice = restoreOutput;

        _registry.DevicesChanged += OnRegistryDevicesChanged;
        _registry.StartPolling();
        SelectOutputInternal(_preferredDeviceId, announce: false);
    }

    public IReadOnlyList<OutputDeviceInfo> ListOutputs() => _registry.Snapshot();

    public void SetAndroidVolume(double value)
    {
        lock (_sync) _androidVolume = Math.Clamp(value, 0.0, 1.0);
    }

    public void SetMasterVolume(double value)
    {
        lock (_sync) _masterVolume = Math.Clamp(value, 0.0, 1.0);
    }

    /// <summary>Reads the real Windows endpoint volume of the current output device.</summary>
    public double GetWindowsVolume()
    {
        lock (_sync) return _outputDevice is null ? 1.0 : _endpointVolume.GetVolume(_outputDevice);
    }

    /// <summary>Sets the real Windows endpoint volume of the current output device.</summary>
    public void SetWindowsVolume(double level)
    {
        IMMDevice? device;
        lock (_sync) device = _outputDevice;
        if (device is not null) _endpointVolume.SetVolume(device, level);
    }

    /// <summary>User-driven output selection (persisted by the service).</summary>
    public void SelectOutput(string? deviceId)
    {
        _preferredDeviceId = deviceId;
        SelectOutputInternal(deviceId, announce: true);
    }

    private void SelectOutputInternal(string? deviceId, bool announce)
    {
        lock (_sync)
        {
            var device = _registry.AcquireDevice(deviceId);
            var fellBack = false;
            if (device is null && !string.IsNullOrEmpty(deviceId))
            {
                device = _registry.AcquireDevice(null);
                fellBack = true;
            }

            if (device is null)
            {
                _log.Error("No usable output device available.");
                StatusMessage?.Invoke("No output device available.");
                return;
            }

            var previous = _outputDevice;
            _outputDevice = device;

            try
            {
                _outputFormat = GetOutputMixFormat(device);
            }
            catch (Exception ex)
            {
                _log.Error("Could not read the output device mix format.", ex);
                StatusMessage?.Invoke("Could not read the output device format.");
                return;
            }

            device.GetId(out var deviceIdResolved);
            var snapshot = _registry.Snapshot().FirstOrDefault(d => d.Id == deviceIdResolved);
            SelectedOutput = snapshot ?? new OutputDeviceInfo(deviceIdResolved, "Output device", false);

            _render.Stop();
            _limiter = new SampleLimiter(
                Math.Max(1, (int)_outputFormat.Channels), 0.95, (int)Math.Max(1u, _outputFormat.SamplesPerSec));
            try
            {
                _render.Start(device, _outputFormat, FillRenderBuffer);
            }
            catch (Exception ex)
            {
                _log.Error("Failed to start the render stream.", ex);
                StatusMessage?.Invoke($"Could not start output on {SelectedOutput.DisplayName}.");
            }

            // If phone capture was running, re-attach it at the new output rate.
            if (_phone.IsAttached)
            {
                _phone.Detach();
                var captureDevice = FindA2dpCaptureDevice();
                if (captureDevice is not null)
                {
                    try
                    {
                        _phone.Attach(captureDevice, (int)_outputFormat.SamplesPerSec, _outputFormat.Channels);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("Failed to re-attach phone capture after output change.", ex);
                    }
                }
            }

            if (fellBack)
                StatusMessage?.Invoke($"Fell back to the default output device ({SelectedOutput.DisplayName}).");
        }

        OutputSelectionChanged?.Invoke();
        if (announce) StatusMessage?.Invoke($"Output device: {SelectedOutput?.DisplayName}");
    }

    private static WaveFormatEx GetOutputMixFormat(IMMDevice device)
    {
        var client = NativeCom.Activate<IAudioClient>(device, CoreAudioConstants.IID_IAudioClient);
        try
        {
            Marshal.ThrowExceptionForHR(client.GetMixFormat(out var pointer));
            try
            {
                return WaveFormatInterop.ReadNormalized(pointer);
            }
            finally
            {
                NativeMethods.CoTaskMemFree(pointer);
            }
        }
        finally
        {
            try { Marshal.ReleaseComObject(client); } catch { /* already released */ }
        }
    }

    /// <summary>
    /// Acquires a fresh COM reference to the current output device.
    /// Used by the auto-playback suppressor to snapshot endpoint sessions.
    /// </summary>
    public IMMDevice? AcquireCurrentOutputDevice()
    {
        lock (_sync) return _outputDevice;
    }

    /// <summary>Finds the active A2DP sink capture endpoint ("... A2DP SNK"), if any.</summary>
    public IMMDevice? FindA2dpCaptureDevice()
    {
        try
        {
            var candidates = _registry.ScanCaptureEndpoints()
                .Where(c => c.Name.Contains("A2DP", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count == 0) return null;

            // Windows keeps at most one active sink endpoint per open connection.
            return _registry.AcquireCaptureDevice(candidates[0].Id);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Attaches phone capture to the current A2DP SNK endpoint. Returns false when the
    /// endpoint is not present yet (the service re-scans for a short while after connecting).
    /// </summary>
    public bool AttachPhoneCapture()
    {
        var captureDevice = FindA2dpCaptureDevice();
        if (captureDevice is null) return false;

        int rate;
        int channels;
        lock (_sync)
        {
            rate = (int)_outputFormat.SamplesPerSec;
            channels = _outputFormat.Channels;
        }

        try
        {
            _phone.Attach(captureDevice, rate, channels);
            PhoneCaptureStateChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Failed to attach phone capture.", ex);
            return false;
        }
    }

    public void DetachPhoneCapture()
    {
        _phone.Detach();
        PhoneCaptureStateChanged?.Invoke();
    }

    private void OnPhoneCaptureStopped()
    {
        _log.Warn("Phone capture stopped unexpectedly (endpoint vanished?). A re-scan will be attempted.");
        PhoneCaptureStateChanged?.Invoke();
    }

    private void OnRegistryDevicesChanged()
    {
        string? selectedId;
        lock (_sync)
        {
            selectedId = null;
            if (_outputDevice is not null)
            {
                try { _outputDevice.GetId(out selectedId); }
                catch { selectedId = null; }
            }
        }

        if (selectedId is null) return;

        var outputs = _registry.Snapshot();
        var stillThere = outputs.Any(d => d.Id == selectedId);

        if (!stillThere)
        {
            _log.Warn($"Selected output device disappeared: {selectedId}");
            StatusMessage?.Invoke("The selected output device was disconnected. Falling back to the default output.");
            SelectOutputInternal(_preferredDeviceId, announce: false);
            return;
        }

        if (RestoreOutputDevice &&
            _preferredDeviceId is not null &&
            _preferredDeviceId != selectedId &&
            outputs.Any(d => d.Id == _preferredDeviceId))
        {
            _log.Info("Preferred output device returned; restoring it.");
            SelectOutputInternal(_preferredDeviceId, announce: false);
            StatusMessage?.Invoke("Restored the selected output device.");
        }
    }

    private void OnOutputLost(string reason)
    {
        _log.Warn($"Output stream lost: {reason}. Falling back.");
        StatusMessage?.Invoke($"Output device lost ({reason}). Falling back to the default output.");

        // The failure is detected on the render thread; do the restart off it to avoid
        // racing with that thread's cleanup.
        ThreadPool.QueueUserWorkItem(_ => SelectOutputInternal(_preferredDeviceId, announce: false));
    }

    /// <summary>
    /// Render callback (called on the render thread): reads buffered phone frames,
    /// applies Android + Master gain, runs the anti-clipping limiter and converts to the
    /// device encoding. Never blocks; starved reads are filled with silence and counted.
    /// </summary>
    private unsafe void FillRenderBuffer(IntPtr bufferPointer, uint frames)
    {
        SampleLimiter? limiter;
        WaveFormatEx format;
        lock (_sync)
        {
            if (_outputDevice is null) return;
            limiter = _limiter;
            format = _outputFormat;
        }

        if (limiter is null) return;

        var channels = format.Channels;
        var sampleCount = (int)frames * channels;
        if (_mixScratch.Length < sampleCount) _mixScratch = new float[sampleCount];
        var mix = _mixScratch.AsSpan(0, sampleCount);

        var got = _phone.ReadFrames(mix); // zero-fills whatever the buffer cannot satisfy
        if (got < frames)
        {
            if (!_underflowEpisode)
            {
                _underflowEpisode = true;
                _underrunEpisodes = Interlocked.Increment(ref _underrunEpisodes);
                _log.Warn($"Phone audio underrun: wrote {got}/{frames} frames (buffered: {_phone.PendingFrames}).");
            }
        }
        else if (_underflowEpisode && _phone.PendingFrames > 0)
        {
            _underflowEpisode = false;
            _log.Info("Phone audio buffer recovered.");
        }

        var android = (float)AndroidVolume;
        var master = (float)MasterVolume;
        if (android != 1f || master != 1f)
        {
            var gain = android * master;
            for (var i = 0; i < sampleCount; i++) mix[i] *= gain;
        }

        for (var f = 0; f < frames; f++)
            limiter.ProcessFrame(mix.Slice(f * channels, channels));

        var byteCount = (int)frames * format.BlockAlign;
        SampleConverter.FloatToBytes(mix, format, new Span<byte>((void*)bufferPointer, byteCount));
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _registry.DevicesChanged -= OnRegistryDevicesChanged;
        _registry.StopPolling();
        _render.Stop();
        _render.Dispose();
        _phone.Dispose();

        lock (_sync) _outputDevice = null;

        _registry.Dispose();
        GC.SuppressFinalize(this);
    }
}