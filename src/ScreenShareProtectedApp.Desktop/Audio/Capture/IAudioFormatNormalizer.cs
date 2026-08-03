namespace ScreenShareProtectedApp.Desktop.Audio.Capture;

public interface IAudioFormatNormalizer
{
    string TargetFormatDescription { get; }

    NormalizedAudioChunk Normalize(AudioChunk audioChunk);
}
