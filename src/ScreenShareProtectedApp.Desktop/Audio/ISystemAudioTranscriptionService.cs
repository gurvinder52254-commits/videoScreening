using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;

namespace ScreenShareProtectedApp.Desktop.Audio;

public interface ISystemAudioTranscriptionService
{
    event Action<SystemAudioTranscriptionStatus>? StatusChanged;

    event Action<TranscriptionSegment>? PartialTranscriptReceived;

    event Action<TranscriptionSegment>? FinalTranscriptReceived;

    bool IsRunning { get; }

    SystemAudioTranscriptionStatus CurrentStatus { get; }

    Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
