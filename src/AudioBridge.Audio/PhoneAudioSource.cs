using System.Runtime.InteropServices;
using AudioBridge.Audio.Dsp;
using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio;

/// <summary>
/// Captures the phone's A2DP stream from the "... A2DP SNK" capture endpoint that the
/// Windows Bluetooth stack creates when an AudioPlaybackConnection is opened. Raw WASAPI
/// capture (shared mode) on a dedicated thread; frames are converted to float, resampled
/// to the output rate, channel-remapped and fed into a thread-safe ring buffer consumed
/// by the render engine.
///
/// The Windows stack does all codec work (SBC/AAC/aptX negotiation and decoding); this
/// class only moves decoded PCM.
/// </summary>
public sealed class PhoneAudioSource : IDisposable
{
    private const long CaptureBufferHns = 3_000_000; // 300 ms
    private const uint BufferFlagSilent = 0x2;       // AUDCLNT_BUFFERFLAGS_SILENT

    private readonly object _sync = new();

    private Thread? _thread;
    private CancellationTokenSource? _cts;
    private IAudioClient? _client;
    private IAudioCaptureClient? _captureClient;
    private WaveFormatEx _format;
    private AudioRingBuffer? _ring;
    private CubicResampler? _resampler;

    // Capture-thread scratch (never touched by other threads).
    private readonly List<float> _resampleScratch = new();
    private float[] _floatScratch = Array.Empty<float>();
    private float[] _remapScratch = Array.Empty<float>();

    private int _captureChannels;
    private int _outputChannels = 2;
    private bool _disposed;

    public bool IsAttached
    {
        get { lock (_sync) return _captureClient is not null; }
    }

    public int PendingFrames
    {
        get { lock (_sync) return _ring?.CountFrames ?? 0; }
    }

    public long OverflowDrops
    {
        get { lock (_sync) return _ring?.OverflowDrops ?? 0; }
    }

    /// <summary>Human-readable description of the captured stream format (diagnostics).</summary>
    public string? CaptureFormatDescription { get; private set; }

    public event Action<string>? StatusMessage;

    /// <summary>Raised when the capture stream died unexpectedly (endpoint vanished, device removed).</summary>
    public event Action? CaptureStopped;

    /// <summary>
    /// Attaches to the A2DP sink capture endpoint. <paramref name="outputSampleRate"/> and
    /// <paramref name="outputChannels"/> describe the current render device; the stream is
    /// converted to match before it reaches the ring buffer.
    /// </summary>
    public void Attach(IMMDevice captureDevice, int outputSampleRate, int outputChannels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (outputSampleRate <= 0 || outputChannels <= 0)
            throw new ArgumentOutOfRangeException(nameof(outputSampleRate));

        Detach();

        var client = NativeCom.Activate<IAudioClient>(captureDevice, CoreAudioConstants.IID_IAudioClient);

        Marshal.ThrowExceptionForHR(client.GetMixFormat(out var formatPointer));
        var format = WaveFormatInterop.ReadNormalized(formatPointer);
        NativeMethods.CoTaskMemFree(formatPointer);

        if (format.SamplesPerSec == 0 || format.BlockAlign == 0)
            throw new InvalidOperationException("The A2DP sink endpoint reported an invalid mix format.");

        var sessionGuid = Guid.Empty;
        var fmt = format;
        Marshal.ThrowExceptionForHR(client.Initialize(
            CoreAudioConstants.ShareModeShared,
            CoreAudioConstants.StreamFlagsNone,
            CaptureBufferHns,
            0,
            ref fmt,
            ref sessionGuid));

        var captureGuid = CoreAudioConstants.IID_IAudioCaptureClient;
        Marshal.ThrowExceptionForHR(client.GetService(ref captureGuid, out var capturePointer));
        var captureClient = (IAudioCaptureClient)Marshal.GetObjectForIUnknown(capturePointer);
        Marshal.Release(capturePointer);

        Marshal.ThrowExceptionForHR(client.Start());

        lock (_sync)
        {
            _format = format;
            _captureChannels = format.Channels;
            _outputChannels = outputChannels;
            CaptureFormatDescription =
                $"{format.SamplesPerSec} Hz, {format.BitsPerSample}-bit, {format.Channels} ch (tag {format.FormatTag})";

            // Two seconds of headroom at the output rate.
            _ring = new AudioRingBuffer(outputSampleRate * outputChannels * 2, outputChannels);
            _resampler = format.SamplesPerSec == (uint)outputSampleRate
                ? null
                : new CubicResampler((int)format.SamplesPerSec, outputSampleRate, _captureChannels);

            _client = client;
            _captureClient = captureClient;
            _cts = new CancellationTokenSource();
        }

        _thread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "AudioBridge.Capture",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();

        StatusMessage?.Invoke($"Phone capture attached: {CaptureFormatDescription}");
    }

    private unsafe void CaptureLoop()
    {
        var client = _client;
        var captureClient = _captureClient;
        var ring = _ring;
        var resampler = _resampler;
        var token = _cts!.Token;
        var format = _format;
        var captureChannels = _captureChannels;
        var outputChannels = _outputChannels;
        var failed = false;

        try
        {
            while (!token.IsCancellationRequested && captureClient is not null && ring is not null)
            {
                if (HResults.Failed(captureClient.GetNextPacketSize(out var nextFrames)) || nextFrames == 0)
                {
                    Thread.Sleep(10);
                    continue;
                }

                if (HResults.Failed(captureClient.GetBuffer(
                        out var bufferPointer, out var frames, out var flags, out _, out _)))
                {
                    failed = true; // device invalidated / removed
                    break;
                }

                try
                {
                    if (frames == 0) continue;

                    var sampleCount = (int)frames * captureChannels;
                    if (_floatScratch.Length < sampleCount) _floatScratch = new float[sampleCount];
                    var floats = _floatScratch.AsSpan(0, sampleCount);

                    if ((flags & BufferFlagSilent) != 0)
                        floats.Clear();
                    else
                        SampleConverter.BytesToFloat(
                            new Span<byte>(bufferPointer.ToPointer(), (int)frames * format.BlockAlign),
                            format, (int)frames, floats);

                    Deliver(floats, (int)frames, ring, resampler, captureChannels, outputChannels);
                }
                finally
                {
                    captureClient.ReleaseBuffer(frames);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch
        {
            failed = true;
        }
        finally
        {
            try { client?.Stop(); } catch { /* device already gone */ }

            lock (_sync)
            {
                if (ReferenceEquals(_client, client))
                {
                    _client = null;
                    _captureClient = null;
                    _ring = null;
                    _resampler = null;
                }
            }

            if (failed)
            {
                StatusMessage?.Invoke("Phone capture stream failed (endpoint removed or Bluetooth glitch).");
                CaptureStopped?.Invoke();
            }
        }
    }

    private void Deliver(ReadOnlySpan<float> floats, int frames, AudioRingBuffer ring,
        CubicResampler? resampler, int captureChannels, int outputChannels)
    {
        if (resampler is null)
        {
            if (captureChannels == outputChannels)
            {
                ring.Write(floats);
                return;
            }

            EnsureRemapScratch(frames * outputChannels);
            var remapped = _remapScratch.AsSpan(0, frames * outputChannels);
            for (var f = 0; f < frames; f++)
            {
                SampleConverter.RemapChannels(
                    floats.Slice(f * captureChannels, captureChannels), captureChannels,
                    remapped.Slice(f * outputChannels, outputChannels), outputChannels);
            }

            ring.Write(remapped);
            return;
        }

        _resampleScratch.Clear();
        resampler.Process(floats, _resampleScratch);
        if (_resampleScratch.Count == 0) return;

        var resampled = CollectionsMarshal.AsSpan(_resampleScratch);
        var outFrames = resampled.Length / captureChannels;
        EnsureRemapScratch(outFrames * outputChannels);
        var remappedOut = _remapScratch.AsSpan(0, outFrames * outputChannels);
        for (var f = 0; f < outFrames; f++)
        {
            SampleConverter.RemapChannels(
                resampled.Slice(f * captureChannels, captureChannels), captureChannels,
                remappedOut.Slice(f * outputChannels, outputChannels), outputChannels);
        }

        ring.Write(remappedOut);
    }

    private void EnsureRemapScratch(int samples)
    {
        if (_remapScratch.Length < samples) _remapScratch = new float[samples];
    }

    /// <summary>Reads resampled output-rate frames; zero-fills when the buffer starves.</summary>
    public int ReadFrames(Span<float> output)
    {
        AudioRingBuffer? ring;
        lock (_sync) ring = _ring;
        return ring?.Read(output) ?? 0;
    }

    /// <summary>Stops capture and releases the stream. Safe to call at any time.</summary>
    public void Detach()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            thread = _thread;
            cts = _cts;
            _thread = null;
            _cts = null;
            _client = null;
            _captureClient = null;
            _ring = null;
            _resampler = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* already disposed */ }
            cts.Dispose();
        }

        if (thread is not null && thread != Thread.CurrentThread)
            thread.Join(TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Detach();
        GC.SuppressFinalize(this);
    }
}