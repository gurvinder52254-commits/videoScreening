using System.Buffers.Binary;
using System.Text;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;

namespace ScreenShareProtectedApp.Tests;

public sealed class PcmWavWriterTests
{
    [Fact]
    public void Wrap_ProducesAReadableRiffHeaderForTheNormalizedFormat()
    {
        var pcm = new byte[3200];
        var wav = PcmWavWriter.Wrap(pcm, sampleRateHz: 16000, channels: 1, bitsPerSample: 16);

        Assert.Equal(PcmWavWriter.HeaderLength + pcm.Length, wav.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));

        Assert.Equal(36u + (uint)pcm.Length, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(4, 4)));
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(16, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2)));   // PCM
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22, 2)));   // mono
        Assert.Equal(16000u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24, 4)));
        Assert.Equal(32000u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(28, 4)));  // byte rate
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(32, 2)));   // block align
        Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34, 2)));  // bits per sample
        Assert.Equal((uint)pcm.Length, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40, 4)));
    }

    [Fact]
    public void Wrap_CopiesThePayloadAfterTheHeader()
    {
        var pcm = new byte[] { 1, 2, 3, 4, 5, 6 };
        var wav = PcmWavWriter.Wrap(pcm, 16000, 1, 16);

        Assert.Equal(pcm, wav[PcmWavWriter.HeaderLength..]);
    }

    [Fact]
    public void PeakAmplitude16_ReturnsZeroForSilence()
    {
        Assert.Equal(0f, PcmWavWriter.PeakAmplitude16(new byte[640]));
    }

    [Fact]
    public void PeakAmplitude16_ReturnsFullScaleForMaximumSample()
    {
        var pcm = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(2, 2), short.MaxValue);

        Assert.Equal(1f, PcmWavWriter.PeakAmplitude16(pcm), precision: 4);
    }

    [Fact]
    public void PeakAmplitude16_UsesMagnitudeSoNegativePeaksCount()
    {
        var pcm = new byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(pcm, -16384);

        Assert.Equal(0.5f, PcmWavWriter.PeakAmplitude16(pcm), precision: 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Wrap_RejectsInvalidSampleRate(int sampleRateHz)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PcmWavWriter.Wrap(new byte[2], sampleRateHz, 1, 16));
    }
}
