using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public sealed class AveragingMonoSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private float[] _sourceBuffer;

    public AveragingMonoSampleProvider(ISampleProvider source)
    {
        _source = source;
        _sourceBuffer = Array.Empty<float>();
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var sourceChannels = _source.WaveFormat.Channels;
        if (sourceChannels <= 1)
        {
            return _source.Read(buffer, offset, count);
        }

        var requiredSourceSamples = count * sourceChannels;
        if (_sourceBuffer.Length < requiredSourceSamples)
        {
            _sourceBuffer = new float[requiredSourceSamples];
        }

        var samplesRead = _source.Read(_sourceBuffer, 0, requiredSourceSamples);
        var framesRead = samplesRead / sourceChannels;

        for (var frameIndex = 0; frameIndex < framesRead; frameIndex++)
        {
            float total = 0;
            var sourceOffset = frameIndex * sourceChannels;
            for (var channelIndex = 0; channelIndex < sourceChannels; channelIndex++)
            {
                total += _sourceBuffer[sourceOffset + channelIndex];
            }

            buffer[offset + frameIndex] = total / sourceChannels;
        }

        return framesRead;
    }
}
