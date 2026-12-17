namespace AudioBridge.Audio.Dsp;

/// <summary>
/// Streaming Catmull-Rom cubic resampler for interleaved float audio.
/// Handles 44.1 kHz &lt;-&gt; 48 kHz (and any other rate pair). Equal rates pass through
/// with a fixed 2-frame latency and exact sample values.
///
/// Thread affinity: must be used from a single producer thread (the capture thread).
/// The resampler keeps a small history window and emits output frames as soon as
/// enough input has arrived, so it adds no unbounded buffering.
/// </summary>
public sealed class CubicResampler
{
    private readonly double _step;      // input frames advanced per output frame
    private readonly int _channels;
    private readonly List<float> _input = new();
    private long _base;                 // absolute input frame index of _input[0]
    private long _available;            // total input frames received so far
    private double _readPos;            // absolute read position of the next output frame

    public bool IsIdentity { get; }

    public CubicResampler(int inputRate, int outputRate, int channels)
    {
        if (inputRate <= 0 || outputRate <= 0) throw new ArgumentOutOfRangeException(nameof(inputRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));

        _channels = channels;
        IsIdentity = inputRate == outputRate;
        _step = (double)inputRate / outputRate;
        _readPos = 1.0; // start at frame 1 so the cubic has a left neighbour
    }

    /// <summary>
    /// Feeds <paramref name="input"/> interleaved float frames and appends the produced
    /// interleaved output frames to <paramref name="output"/>.
    /// </summary>
    public void Process(ReadOnlySpan<float> input, List<float> output)
    {
        if (input.Length == 0) return;

        _input.AddRange(input.ToArray());
        _available += input.Length / _channels;

        // Emit while the cubic window [i-1 .. i+2] is fully available.
        while (true)
        {
            var i = (long)Math.Floor(_readPos);
            if (i + 2 > _available - 1) break;

            EmitFrame(output, i);
            _readPos += _step;
        }

        Compact();
    }

    /// <summary>Drops any buffered input that can never be read again (called on detach).</summary>
    public void Reset()
    {
        _input.Clear();
        _base = 0;
        _available = 0;
        _readPos = 1.0;
    }

    private void EmitFrame(List<float> output, long i)
    {
        var t = (float)(_readPos - i);

        // Catmull-Rom weights.
        var t2 = t * t;
        var t3 = t2 * t;
        var w0 = -0.5f * t + t2 - 0.5f * t3;
        var w1 = 1.0f - 2.5f * t2 + 1.5f * t3;
        var w2 = 0.5f * t + 2.0f * t2 - 1.5f * t3;
        var w3 = -0.5f * t2 + 0.5f * t3;

        var im1 = ClampIndex(i - 1);
        var i0 = ClampIndex(i);
        var ip1 = ClampIndex(i + 1);
        var ip2 = ClampIndex(i + 2);

        for (var c = 0; c < _channels; c++)
        {
            var y0 = _input[(int)((im1 - _base) * _channels + c)];
            var y1 = _input[(int)((i0 - _base) * _channels + c)];
            var y2 = _input[(int)((ip1 - _base) * _channels + c)];
            var y3 = _input[(int)((ip2 - _base) * _channels + c)];
            output.Add(w0 * y0 + w1 * y1 + w2 * y2 + w3 * y3);
        }
    }

    private long ClampIndex(long index)
    {
        if (index < _base) return _base;
        if (index > _available - 1) return _available - 1;
        return index;
    }

    private void Compact()
    {
        // Keep from two frames before the read position onwards.
        var keepFrom = (long)Math.Floor(_readPos) - 2;
        if (keepFrom <= _base) return;

        var removeFrames = (int)Math.Min(keepFrom - _base, _available - _base - 1);
        if (removeFrames <= 0) return;

        _input.RemoveRange(0, removeFrames * _channels);
        _base += removeFrames;
    }
}