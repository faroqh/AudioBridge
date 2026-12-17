using System.Runtime.InteropServices;
using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio;

/// <summary>
/// Shared-mode WASAPI render engine that writes the bridged phone stream to one output
/// device. A dedicated writer thread keeps a ~100 ms buffer topped up in device-period
/// chunks; when the source buffer starves, silence is written (counted by the pipeline)
/// instead of blocking or glitching.
///
/// Any failing WASAPI call (typically AUDCLNT_E_DEVICE_INVALIDATED when the device is
/// unplugged or its format changes) ends the run and raises <see cref="OutputLost"/> so
/// the service can fall back to another device.
///
/// COM interface declarations and GUIDs live in Interop/ComInterop.cs (verified against
/// the Windows SDK IDL).
/// </summary>
public sealed class WasapiRenderEngine : IDisposable
{
    private const long BufferDurationHns = 1_000_000; // 100 ms in 100 ns units

    private readonly object _sync = new();

    private Thread? _thread;
    private CancellationTokenSource? _cts;
    private IAudioClient? _audioClient;
    private IAudioRenderClient? _renderClient;
    private WaveFormatEx _format;
    private uint _bufferSizeFrames;
    private uint _periodFrames = 480;
    private Action<IntPtr, uint>? _fill;
    private bool _disposed;
    private volatile bool _running;

    /// <summary>Raised when the output device disappeared or the stream was invalidated.</summary>
    public event Action<string>? OutputLost;

    public bool IsRunning
    {
        get { lock (_sync) return _running; }
    }

    /// <summary>
    /// Starts rendering <paramref name="device"/> in shared mode.
    /// <paramref name="fillBuffer"/> is called with the WASAPI buffer pointer and the frame
    /// count to fill; it must never throw and must fill every sample.
    /// </summary>
    public void Start(IMMDevice device, WaveFormatEx format, Action<IntPtr, uint> fillBuffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Stop();

        try
        {
            var audioClient = NativeCom.Activate<IAudioClient>(device, CoreAudioConstants.IID_IAudioClient);

            var sessionGuid = Guid.Empty;
            var fmt = format;
            Marshal.ThrowExceptionForHR(audioClient.Initialize(
                CoreAudioConstants.ShareModeShared,
                CoreAudioConstants.StreamFlagsNone,
                BufferDurationHns,
                0,
                ref fmt,
                ref sessionGuid));

            Marshal.ThrowExceptionForHR(audioClient.GetBufferSize(out var bufferSizeFrames));
            Marshal.ThrowExceptionForHR(audioClient.GetDevicePeriod(out var defaultPeriod, out _));

            var periodFrames = (uint)(defaultPeriod * format.SamplesPerSec / 10_000_000L);

            var renderGuid = CoreAudioConstants.IID_IAudioRenderClient;
            Marshal.ThrowExceptionForHR(audioClient.GetService(ref renderGuid, out var servicePointer));
            var renderClient = (IAudioRenderClient)Marshal.GetObjectForIUnknown(servicePointer);
            Marshal.Release(servicePointer);

            Marshal.ThrowExceptionForHR(audioClient.Start());

            lock (_sync)
            {
                _audioClient = audioClient;
                _renderClient = renderClient;
                _format = format;
                _bufferSizeFrames = bufferSizeFrames;
                _periodFrames = periodFrames == 0 ? 480 : periodFrames;
                _fill = fillBuffer;
                _cts = new CancellationTokenSource();
                _running = true;
            }

            _thread = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = "AudioBridge.Render",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
        }
        catch
        {
            lock (_sync)
            {
                _audioClient = null;
                _renderClient = null;
                _running = false;
            }

            throw;
        }
    }

    private void RunLoop()
    {
        // Snapshot the COM references this thread owns; a concurrent restart must never
        // have its state touched by this thread's cleanup.
        var client = _audioClient;
        var render = _renderClient;
        var fill = _fill;
        var token = _cts!.Token;
        var sleepMs = Math.Clamp((int)(_periodFrames * 1000L / Math.Max(1, (long)_format.SamplesPerSec) / 2), 4, 50);
        var failed = false;

        try
        {
            while (!token.IsCancellationRequested && client is not null && render is not null && fill is not null)
            {
                if (HResults.Failed(client.GetCurrentPadding(out var padding)))
                {
                    failed = true;
                    break;
                }

                var space = _bufferSizeFrames > padding ? _bufferSizeFrames - padding : 0;
                if (space == 0)
                {
                    Thread.Sleep(sleepMs);
                    continue;
                }

                var frames = Math.Min(space, _periodFrames * 2);
                if (HResults.Failed(render.GetBuffer(frames, out var bufferPointer)))
                {
                    failed = true;
                    break;
                }

                int releaseHr;
                try
                {
                    fill(bufferPointer, frames);
                    releaseHr = render.ReleaseBuffer(frames, 0);
                }
                catch
                {
                    failed = true;
                    break;
                }

                if (HResults.Failed(releaseHr))
                {
                    failed = true;
                    break;
                }

                Thread.Sleep(sleepMs);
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
                if (ReferenceEquals(_thread, Thread.CurrentThread) || _thread is null)
                {
                    _running = false;
                    if (ReferenceEquals(_audioClient, client)) _audioClient = null;
                    if (ReferenceEquals(_renderClient, render)) _renderClient = null;
                }
            }

            if (failed && !token.IsCancellationRequested)
                OutputLost?.Invoke("the output device was removed, changed or invalidated");
        }
    }

    /// <summary>Stops rendering and releases the stream. Safe to call at any time, including from the render thread.</summary>
    public void Stop()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            thread = _thread;
            cts = _cts;
            _thread = null;
            _cts = null;
            _running = false;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* already disposed */ }
            cts.Dispose();
        }

        if (thread is not null && thread != Thread.CurrentThread)
            thread.Join(TimeSpan.FromSeconds(2));

        lock (_sync)
        {
            _audioClient = null;
            _renderClient = null;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Stop();
        GC.SuppressFinalize(this);
    }
}