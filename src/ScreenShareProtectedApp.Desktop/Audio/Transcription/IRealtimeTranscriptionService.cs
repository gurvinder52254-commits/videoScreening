namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public interface IRealtimeTranscriptionService
{
    event Action<TranscriptionSegment>? PartialTranscriptReceived;

    event Action<TranscriptionSegment>? FinalTranscriptReceived;

    event Action<TranscriptionError>? TranscriptionFailed;

    string ProviderDisplayName { get; }

    Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken);

    Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken);

    Task StopSessionAsync(CancellationToken cancellationToken);
}
