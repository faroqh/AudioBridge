using AudioBridge.Audio.Dsp;
using AudioBridge.Audio.Interop;
using Xunit;

namespace AudioBridge.Tests;

public class SampleLimiterTests
{
    [Fact]
    public void LoudSignalIsLimitedToCeiling()
    {
        var limiter = new SampleLimiter(2, ceiling: 0.5, sampleRate: 48000);
        var frame = new float[2];
        var peak = 0.0;

        for (var i = 0; i < 4800; i++) // 100 ms of 1 kHz at amplitude 2.0
        {
            var t = i / 48000.0;
            frame[0] = (float)(2.0 * Math.Sin(2 * Math.PI * 1000 * t));
            frame[1] = frame[0];
            limiter.ProcessFrame(frame);
            peak = Math.Max(peak, Math.Max(Math.Abs(frame[0]), Math.Abs(frame[1])));
        }

        Assert.True(peak <= 0.5 + 1e-3, $"Peak {peak} exceeded the ceiling.");
    }

    [Fact]
    public void QuietSignalPassesUnchanged()
    {
        var limiter = new SampleLimiter(1, 0.95, 48000);
        var frame = new[] { 0.3f };
        limiter.ProcessFrame(frame);
        Assert.Equal(0.3f, frame[0], 5);
    }

    [Fact]
    public void EnvelopeRecoversAfterLoudPassage()
    {
        var limiter = new SampleLimiter(1, 0.5, 48000);
        var loud = new[] { 2.0f };
        for (var i = 0; i < 480; i++) limiter.ProcessFrame(loud);

        // ~0.5 s of quiet at the 100 ms release time constant: the envelope must be back
        // near unity, so a fresh 0.4 sample passes through almost unchanged.
        var quiet = new[] { 0.4f };
        for (var i = 0; i < 24000; i++)
        {
            quiet[0] = 0.4f; // ProcessFrame is in-place; reset the input each iteration
            limiter.ProcessFrame(quiet);
        }

        Assert.True(quiet[0] > 0.39, $"Envelope did not recover: {quiet[0]}");
    }
}

public class CubicResamplerTests
{
    [Fact]
    public void IdentityRatePassesSamplesThrough()
    {
        var resampler = new CubicResampler(48000, 48000, 2);
        var input = new float[480 * 2];
        for (var i = 0; i < input.Length; i++) input[i] = i * 0.001f;

        var output = new List<float>();
        resampler.Process(input, output);

        Assert.True(output.Count >= 470, $"Too few output frames: {output.Count}");

        // Identity mode emits input[j+1..] exactly (cubic at integer positions).
        for (var j = 0; j < Math.Min(output.Count / 2, input.Length / 2 - 2); j++)
            Assert.Equal(input[(j + 1) * 2], output[j * 2], 4);
    }

    [Fact]
    public void Upsample441To48ScalesLengthProportionally()
    {
        var resampler = new CubicResampler(44100, 48000, 1);
        var input = new float[44100];
        for (var i = 0; i < input.Length; i++) input[i] = (float)Math.Sin(i * 0.01);

        var output = new List<float>();
        foreach (var chunk in Chunk(input, 4410)) resampler.Process(chunk, output);

        Assert.InRange(output.Count, 47800, 48300);
    }

    [Fact]
    public void RoundTrip441_48_441PreservesSignal()
    {
        var up = new CubicResampler(44100, 48000, 1);
        var down = new CubicResampler(48000, 44100, 1);

        var original = new float[44100];
        for (var i = 0; i < original.Length; i++)
            original[i] = (float)Math.Sin(2 * Math.PI * 440 * i / 44100.0);

        var middle = new List<float>();
        up.Process(original, middle);
        var back = new List<float>();
        down.Process(middle.ToArray(), back);

        // Find the best alignment (the pipeline adds a small constant latency).
        var bestRms = double.MaxValue;
        for (var shift = -8; shift <= 8; shift++)
        {
            var sum = 0.0;
            var n = 0;
            for (var i = 10; i < Math.Min(back.Count, original.Length) - 10; i++)
            {
                var j = i + shift;
                if (j < 0 || j >= original.Length) continue;
                var error = back[i] - original[j];
                sum += error * error;
                n++;
            }

            if (n > 0) bestRms = Math.Min(bestRms, sum / n);
        }

        Assert.True(Math.Sqrt(bestRms) < 0.02, $"Round-trip RMS error too high: {Math.Sqrt(bestRms)}");
    }

    private static IEnumerable<float[]> Chunk(float[] source, int size)
    {
        for (var i = 0; i < source.Length; i += size)
            yield return source[i..Math.Min(i + size, source.Length)];
    }
}

public class AudioRingBufferTests
{
    [Fact]
    public void WriteReadRoundTrip()
    {
        var ring = new AudioRingBuffer(100, 2);
        var data = new float[20];
        for (var i = 0; i < data.Length; i++) data[i] = i;
        ring.Write(data);

        var output = new float[20];
        var read = ring.Read(output);

        Assert.Equal(10, read); // 20 samples / 2 channels
        Assert.Equal(data, output);
        Assert.Equal(0, ring.CountFrames);
    }

    [Fact]
    public void UnderflowZeroFillsAndCounts()
    {
        var ring = new AudioRingBuffer(100, 2);
        ring.Write(new[] { 1f, 2f, 3f, 4f }); // 2 frames

        var output = new float[20]; // request 10 frames
        output[0] = 99f;             // must be overwritten by the available data
        var read = ring.Read(output);

        Assert.Equal(2, read);
        Assert.Equal(1, ring.UnderflowEvents);
        Assert.Equal(1f, output[0]);
        Assert.Equal(2f, output[1]);
        Assert.Equal(0f, output[4]); // zero-filled beyond available data
    }

    [Fact]
    public void OverflowDropsOldestAndCounts()
    {
        var ring = new AudioRingBuffer(10, 1);
        ring.Write(Enumerable.Range(0, 8).Select(v => (float)v).ToArray());
        ring.Write(Enumerable.Range(100, 6).Select(v => (float)v).ToArray()); // 8+6 > 10

        Assert.Equal(4, ring.OverflowDrops); // oldest 4 frames dropped
        Assert.Equal(10, ring.CountFrames);

        var output = new float[10];
        ring.Read(output);

        Assert.Equal(new[] { 4f, 5f, 6f, 7f, 100f, 101f, 102f, 103f, 104f, 105f }, output);
    }

    [Fact]
    public void WrapAroundReadsInOrder()
    {
        var ring = new AudioRingBuffer(8, 1);
        ring.Write(Enumerable.Range(0, 6).Select(v => (float)v).ToArray());
        ring.Read(new float[4]);                                   // consume 0..3
        ring.Write(Enumerable.Range(10, 4).Select(v => (float)v).ToArray()); // wraps

        var output = new float[6];
        var read = ring.Read(output);

        Assert.Equal(6, read);
        Assert.Equal(new[] { 4f, 5f, 10f, 11f, 12f, 13f }, output);
    }
}

public class SampleConverterTests
{
    private static WaveFormatEx Pcm(int channels, int bits, int rate) => new()
    {
        FormatTag = 1,
        Channels = (ushort)channels,
        SamplesPerSec = (uint)rate,
        BlockAlign = (ushort)(channels * bits / 8),
        BitsPerSample = (ushort)bits,
    };

    private static WaveFormatEx Float(int channels, int rate) => new()
    {
        FormatTag = 3,
        Channels = (ushort)channels,
        SamplesPerSec = (uint)rate,
        BlockAlign = (ushort)(channels * 4),
        BitsPerSample = 32,
    };

    [Fact]
    public void FloatToPcm16RoundTrip()
    {
        var format = Pcm(2, 16, 48000);
        var input = new[] { 0.5f, -0.5f, 0.0f, 0.25f };
        var bytes = new byte[input.Length * 2];

        SampleConverter.FloatToBytes(input, format, bytes);
        var output = new float[input.Length];
        SampleConverter.BytesToFloat(bytes, format, 2, output);

        for (var i = 0; i < input.Length; i++)
            Assert.Equal(input[i], output[i], 2); // 16-bit quantization tolerance
    }

    [Fact]
    public void FloatToPcm24RoundTrip()
    {
        var format = Pcm(2, 24, 44100);
        var input = new[] { 0.75f, -0.75f, 0.1f, -0.1f };
        var bytes = new byte[input.Length * 3];

        SampleConverter.FloatToBytes(input, format, bytes);
        var output = new float[input.Length];
        SampleConverter.BytesToFloat(bytes, format, 2, output);

        for (var i = 0; i < input.Length; i++)
            Assert.Equal(input[i], output[i], 2);
    }

    [Fact]
    public void Float32RoundTrip()
    {
        var format = Float(2, 48000);
        var input = new[] { 0.123f, -0.456f, 0.789f, 0.0f };
        var bytes = new byte[input.Length * 4];

        SampleConverter.FloatToBytes(input, format, bytes);
        var output = new float[input.Length];
        SampleConverter.BytesToFloat(bytes, format, 2, output);

        for (var i = 0; i < input.Length; i++)
            Assert.Equal(input[i], output[i], 5);
    }

    [Fact]
    public void OutOfRangeIsClamped()
    {
        var format = Pcm(1, 16, 48000);
        var input = new[] { 2.0f, -2.0f };
        var bytes = new byte[input.Length * 2];

        SampleConverter.FloatToBytes(input, format, bytes);
        var output = new float[input.Length];
        SampleConverter.BytesToFloat(bytes, format, 2, output);

        Assert.InRange(output[0], 0.99f, 1.0f);
        Assert.InRange(output[1], -1.0f, -0.99f);
    }

    [Fact]
    public void ChannelRemapMonoToStereoAndBack()
    {
        // One frame: mono 0.25 -> stereo 0.25/0.25
        var frameMono = new[] { 0.25f };
        var frameStereo = new float[2];
        SampleConverter.RemapChannels(frameMono, 1, frameStereo, 2);
        Assert.Equal(0.25f, frameStereo[0]);
        Assert.Equal(0.25f, frameStereo[1]);

        // One frame: stereo 0.5/0.9 -> mono 0.7
        var stereo = new[] { 0.5f, 0.9f };
        var mono = new float[1];
        SampleConverter.RemapChannels(stereo, 2, mono, 1);
        Assert.Equal(0.7f, mono[0], 4);
    }
}