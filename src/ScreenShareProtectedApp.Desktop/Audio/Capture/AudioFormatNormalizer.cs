using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public sealed class AudioFormatNormalizer : IAudioFormatNormalizer
{
    private readonly SystemAudioTranscriptionOptions _options;

    public AudioFormatNormalizer(IOptions<SystemAudioTranscriptionOptions> options)
    {
        _options = options.Value;
    }

    public string TargetFormatDescription =>
        $"{_options.TargetSampleRateHz} Hz, PCM {_options.TargetBitsPerSample}-bit, mono";

    public NormalizedAudioChunk Normalize(AudioChunk audioChunk)
    {
        if (_options.TargetChannels != 1)
        {
            throw new InvalidOperationException("The current transcription pipeline supports mono output only.");
        }

        if (_options.TargetBitsPerSample != 16)
        {
            throw new InvalidOperationException("The current transcription pipeline supports 16-bit PCM output only.");
        }

        using var memoryStream = new MemoryStream(audioChunk.Buffer, 0, audioChunk.BytesRecorded, writable: false);
        using var rawSource = new RawSourceWaveStream(memoryStream, audioChunk.WaveFormat);

        ISampleProvider sampleProvider = rawSource.ToSampleProvider();
        if (sampleProvider.WaveFormat.Channels > 1)
        {
            sampleProvider = new AveragingMonoSampleProvider(sampleProvider);
        }

        if (sampleProvider.WaveFormat.SampleRate != _options.TargetSampleRateHz)
        {
            sampleProvider = new WdlResamplingSampleProvider(sampleProvider, _options.TargetSampleRateHz);
        }

        var floatBuffer = ArrayPool<float>.Shared.Rent(4096);
        var writer = new ArrayBufferWriter<byte>();
        var audiblePeak = 0f;

        try
        {
            while (true)
            {
                var samplesRead = sampleProvider.Read(floatBuffer, 0, floatBuffer.Length);
                if (samplesRead == 0)
                {
                    break;
                }

                var targetSpan = writer.GetSpan(samplesRead * sizeof(short));
                for (var sampleIndex = 0; sampleIndex < samplesRead; sampleIndex++)
                {
                    var clamped = Math.Clamp(floatBuffer[sampleIndex], -1f, 1f);
                    audiblePeak = Math.Max(audiblePeak, Math.Abs(clamped));

                    var sampleValue = (short)Math.Round(clamped * short.MaxValue, MidpointRounding.AwayFromZero);
                    BinaryPrimitives.WriteInt16LittleEndian(
                        targetSpan.Slice(sampleIndex * sizeof(short), sizeof(short)),
                        sampleValue);
                }

                writer.Advance(samplesRead * sizeof(short));
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(floatBuffer);
        }

        var normalizedBytes = writer.WrittenMemory.ToArray();
        var bytesPerSecond = _options.TargetSampleRateHz * (_options.TargetBitsPerSample / 8) * _options.TargetChannels;
        var duration = bytesPerSecond == 0
            ? TimeSpan.Zero
            : TimeSpan.FromSeconds(normalizedBytes.Length / (double)bytesPerSecond);

        return new NormalizedAudioChunk(
            normalizedBytes,
            _options.TargetSampleRateHz,
            _options.TargetChannels,
            _options.TargetBitsPerSample,
            audioChunk.CapturedAt,
            duration,
            audiblePeak >= _options.SilenceThreshold);
    }
}
