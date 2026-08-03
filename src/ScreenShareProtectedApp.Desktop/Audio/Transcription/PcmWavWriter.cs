using System.Buffers.Binary;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

/// <summary>
/// Wraps raw PCM bytes in a minimal 44-byte RIFF/WAVE container. Needed because Groq speech-to-text
/// accepts container formats rather than headerless PCM.
/// </summary>
public static class PcmWavWriter
{
    public const int HeaderLength = 44;

    public static byte[] Wrap(ReadOnlySpan<byte> pcm, int sampleRateHz, short channels, short bitsPerSample)
    {
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz));
        }

        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels));
        }

        if (bitsPerSample <= 0 || bitsPerSample % 8 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
        }

        var blockAlign = (short)(channels * (bitsPerSample / 8));
        var byteRate = sampleRateHz * blockAlign;
        var buffer = new byte[HeaderLength + pcm.Length];
        var span = buffer.AsSpan();

        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], (uint)(36 + pcm.Length));
        "WAVE"u8.CopyTo(span[8..12]);

        "fmt "u8.CopyTo(span[12..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], 16);          // fmt chunk size
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..22], 1);           // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..24], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..28], (uint)sampleRateHz);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..32], (uint)byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..34], (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..36], (ushort)bitsPerSample);

        "data"u8.CopyTo(span[36..40]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..44], (uint)pcm.Length);
        pcm.CopyTo(span[HeaderLength..]);

        return buffer;
    }

    /// <summary>
    /// Peak amplitude of 16-bit little-endian PCM, normalized to 0..1.
    /// </summary>
    public static float PeakAmplitude16(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0f;
        for (var offset = 0; offset + 1 < pcm16.Length; offset += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(offset, 2));
            var magnitude = Math.Abs(sample / (float)short.MaxValue);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
        }

        return peak;
    }
}
