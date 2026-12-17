using System.Buffers.Binary;
using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio.Dsp;

/// <summary>
/// Converts between interleaved float32 and the PCM/float encodings that WASAPI endpoints
/// commonly expose (32-bit float, 16-bit PCM, 24-bit PCM packed, 32-bit PCM), identified
/// by normalized WAVEFORMATEX (tag 3 = float, tag 1 = PCM). Pure functions - unit tested.
/// </summary>
public static class SampleConverter
{
    /// <summary>
    /// Converts <paramref name="source"/> (in <paramref name="format"/>'s encoding) to float.
    /// </summary>
    public static void BytesToFloat(ReadOnlySpan<byte> source, WaveFormatEx format, int frames, Span<float> destination)
    {
        var samples = frames * format.Channels;
        switch (format.FormatTag, format.BitsPerSample)
        {
            case (3, 32):
                for (var i = 0; i < samples; i++)
                    destination[i] = BinaryPrimitives.ReadSingleLittleEndian(source.Slice(i * 4, 4));
                break;

            case (1, 16):
                for (var i = 0; i < samples; i++)
                    destination[i] = BinaryPrimitives.ReadInt16LittleEndian(source.Slice(i * 2, 2)) / 32768f;
                break;

            case (1, 32):
                for (var i = 0; i < samples; i++)
                    destination[i] = BinaryPrimitives.ReadInt32LittleEndian(source.Slice(i * 4, 4)) / 2147483648f;
                break;

            case (1, 24):
                for (var i = 0; i < samples; i++)
                {
                    var b0 = source[i * 3];
                    var b1 = source[i * 3 + 1];
                    var b2 = source[i * 3 + 2];
                    var value = b0 | (b1 << 8) | (b2 << 16);
                    if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000); // sign-extend
                    destination[i] = value / 8388608f;
                }
                break;

            default:
                throw new NotSupportedException(
                    $"Unsupported capture format: tag {format.FormatTag}, {format.BitsPerSample}-bit.");
        }
    }

    /// <summary>Converts <paramref name="source"/> float samples to <paramref name="format"/>'s encoding.</summary>
    public static void FloatToBytes(ReadOnlySpan<float> source, WaveFormatEx format, Span<byte> destination)
    {
        var samples = source.Length;
        switch (format.FormatTag, format.BitsPerSample)
        {
            case (3, 32):
                for (var i = 0; i < samples; i++)
                    BinaryPrimitives.WriteSingleLittleEndian(destination.Slice(i * 4, 4), source[i]);
                break;

            case (1, 16):
                for (var i = 0; i < samples; i++)
                {
                    var clamped = Math.Clamp(source[i], -1f, 1f);
                    BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(i * 2, 2), (short)(clamped * short.MaxValue));
                }
                break;

            case (1, 32):
                for (var i = 0; i < samples; i++)
                {
                    var clamped = Math.Clamp(source[i], -1f, 1f);
                    BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(i * 4, 4), (int)(clamped * int.MaxValue));
                }
                break;

            case (1, 24):
                for (var i = 0; i < samples; i++)
                {
                    var clamped = Math.Clamp(source[i], -1f, 1f);
                    var value = (int)(clamped * 8388608f);
                    destination[i * 3] = (byte)(value & 0xFF);
                    destination[i * 3 + 1] = (byte)((value >> 8) & 0xFF);
                    destination[i * 3 + 2] = (byte)((value >> 16) & 0xFF);
                }
                break;

            default:
                throw new NotSupportedException(
                    $"Unsupported output format: tag {format.FormatTag}, {format.BitsPerSample}-bit.");
        }
    }

    /// <summary>
    /// Maps a captured frame with <paramref name="sourceChannels"/> channels onto a frame
    /// with <paramref name="destinationChannels"/> channels (mono down-mix, duplicate for
    /// 1-&gt;2, first-available for exotic cases).
    /// </summary>
    public static void RemapChannels(ReadOnlySpan<float> sourceFrame, int sourceChannels,
        Span<float> destinationFrame, int destinationChannels)
    {
        if (sourceChannels == destinationChannels)
        {
            sourceFrame.CopyTo(destinationFrame);
            return;
        }

        if (sourceChannels == 1 && destinationChannels == 2)
        {
            destinationFrame[0] = sourceFrame[0];
            destinationFrame[1] = sourceFrame[0];
            return;
        }

        if (sourceChannels == 2 && destinationChannels == 1)
        {
            destinationFrame[0] = (sourceFrame[0] + sourceFrame[1]) * 0.5f;
            return;
        }

        for (var c = 0; c < destinationChannels; c++)
            destinationFrame[c] = c < sourceChannels ? sourceFrame[c] : 0f;
    }
}