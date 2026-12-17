namespace AudioBridge.Audio.Dsp;

/// <summary>
/// Per-channel feed-forward peak limiter used to guarantee the bridged stream can never
/// clip the output device. Samples above <see cref="Ceiling"/> are attenuated with an
/// instant attack; the gain envelope then releases exponentially towards unity, which
/// keeps transients intact between loud passages.
///
/// Pure DSP: no IO, no threads - fully unit-testable.
/// </summary>
public sealed class SampleLimiter
{
    /// <summary>Release time constant in seconds (~100 ms gives smooth, click-free recovery).</summary>
    public const double ReleaseSeconds = 0.1;

    private readonly double[] _envelope;
    private readonly double _releaseCoeff;

    public double Ceiling { get; }

    public SampleLimiter(int channels, double ceiling = 0.95, int sampleRate = 48000)
    {
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (ceiling <= 0 || ceiling > 1) throw new ArgumentOutOfRangeException(nameof(ceiling));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));

        Ceiling = ceiling;
        _channels = channels;
        _envelope = new double[channels];
        Array.Fill(_envelope, 1.0);
        _releaseCoeff = 1.0 - Math.Exp(-1.0 / (sampleRate * ReleaseSeconds));
    }

    private readonly int _channels;

    public void Reset() => Array.Fill(_envelope, 1.0);

    /// <summary>Processes one interleaved frame in place.</summary>
    public void ProcessFrame(Span<float> frame)
    {
        var frames = frame.Length / _channels;
        for (var f = 0; f < frames; f++)
        {
            var offset = f * _channels;
            for (var c = 0; c < _channels; c++)
            {
                var index = offset + c;
                var sample = frame[index];
                var magnitude = Math.Abs((double)sample);

                if (magnitude > Ceiling)
                {
                    // Instant attack: reduce gain just enough to reach the ceiling.
                    var target = Ceiling / magnitude;
                    if (target < _envelope[c]) _envelope[c] = target;
                }
                else
                {
                    // Smooth release back to unity.
                    _envelope[c] += (1.0 - _envelope[c]) * _releaseCoeff;
                    if (_envelope[c] > 1.0) _envelope[c] = 1.0;
                }

                frame[index] = (float)(sample * _envelope[c]);
            }
        }
    }
}