namespace AudioBridge.Audio.Dsp;

/// <summary>
/// Thread-safe single-producer/single-consumer ring buffer of interleaved float frames.
/// Overflow policy: drop the oldest frames (the bridge must never block the capture
/// thread). Underflow policy: return what is available and zero-fill the rest (the
/// render thread must never block either); both events are counted for diagnostics.
///
/// Layout: _head is the write position; the read (tail) position is derived as
/// (head - count) mod capacity, so a read never moves _head.
/// </summary>
public sealed class AudioRingBuffer
{
    private readonly float[] _buffer;
    private readonly int _capacityFrames;
    private readonly int _channels;
    private readonly object _sync = new();

    private int _head;  // write position, in frames
    private int _count; // stored frames

    public int CapacityFrames => _capacityFrames;
    public int Channels => _channels;

    public long OverflowDrops { get; private set; }
    public long UnderflowEvents { get; private set; }

    public AudioRingBuffer(int capacityFrames, int channels)
    {
        if (capacityFrames <= 0) throw new ArgumentOutOfRangeException(nameof(capacityFrames));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        _capacityFrames = capacityFrames;
        _channels = channels;
        _buffer = new float[capacityFrames * channels];
    }

    public int CountFrames
    {
        get { lock (_sync) return _count; }
    }

    /// <summary>Writes interleaved frames; drops oldest data on overflow.</summary>
    public void Write(ReadOnlySpan<float> interleaved)
    {
        if (interleaved.IsEmpty) return;
        var frames = interleaved.Length / _channels;
        if (frames == 0) return;

        lock (_sync)
        {
            if (frames > _capacityFrames)
            {
                // A single write larger than the whole buffer: keep the newest part only.
                var dropped = frames - _capacityFrames;
                OverflowDrops += dropped;
                interleaved.Slice(dropped * _channels).CopyTo(_buffer);
                _head = 0;
                _count = _capacityFrames;
                return;
            }

            if (_count + frames > _capacityFrames)
            {
                // Drop the oldest frames and compact the survivors to the front so the
                // incoming data lands contiguously after them.
                var dropped = _count + frames - _capacityFrames;
                OverflowDrops += dropped;
                var kept = _count - dropped;

                var scratch = new float[kept * _channels];
                var keptStart = Modulo(_head - kept);
                var firstPart = Math.Min(kept, _capacityFrames - keptStart);
                _buffer.AsSpan(keptStart * _channels, firstPart * _channels).CopyTo(scratch);
                if (kept > firstPart)
                    _buffer.AsSpan(0, (kept - firstPart) * _channels)
                        .CopyTo(scratch.AsSpan(firstPart * _channels));

                Array.Copy(scratch, _buffer, scratch.Length);
                _head = kept;
                _count = kept;
            }

            var first = Math.Min(frames, _capacityFrames - _head);
            var firstSamples = first * _channels;
            interleaved.Slice(0, firstSamples).CopyTo(_buffer.AsSpan(_head * _channels, firstSamples));

            if (first < frames)
            {
                var rest = (frames - first) * _channels;
                interleaved.Slice(firstSamples, rest).CopyTo(_buffer.AsSpan(0, rest));
            }

            _head = Modulo(_head + frames);
            _count += frames;
        }
    }

    /// <summary>
    /// Reads up to <paramref name="output"/>.Length worth of frames. Returns the number of
    /// frames actually available (may be fewer; the remainder of <paramref name="output"/>
    /// is zero-filled). Counts an underflow event when the buffer could not satisfy the read.
    /// </summary>
    public int Read(Span<float> output)
    {
        var requested = output.Length / _channels;
        lock (_sync)
        {
            var available = Math.Min(_count, requested);
            if (available < requested) UnderflowEvents++;

            if (available > 0)
            {
                var tail = Modulo(_head - _count);
                var first = Math.Min(available, _capacityFrames - tail);
                var firstSamples = first * _channels;
                _buffer.AsSpan(tail * _channels, firstSamples).CopyTo(output);

                if (first < available)
                {
                    var rest = (available - first) * _channels;
                    _buffer.AsSpan(0, rest).CopyTo(output.Slice(firstSamples, rest));
                }

                _count -= available; // the tail advances implicitly (derived from head/count)
            }

            // Zero-fill anything beyond the available data (silence, never garbage).
            output.Slice(available * _channels).Clear();
            return available;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _head = 0;
            _count = 0;
        }
    }

    private int Modulo(int value)
    {
        var result = value % _capacityFrames;
        return result < 0 ? result + _capacityFrames : result;
    }
}