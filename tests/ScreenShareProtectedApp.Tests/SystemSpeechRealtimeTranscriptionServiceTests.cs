using System.Speech.Recognition;
using Microsoft.Extensions.Logging.Abstractions;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;

namespace ScreenShareProtectedApp.Tests;

public sealed class SystemSpeechRealtimeTranscriptionServiceTests
{
    [Fact(Skip = "Windows Speech runtime behavior is machine-dependent and is no longer the default transcription provider.")]
    public async Task StartSessionAsync_AcceptsLiveAudioStream_WhenRecognizerIsInstalled()
    {
        if (SpeechRecognitionEngine.InstalledRecognizers().Count == 0)
        {
            return;
        }

        using var service = new SystemSpeechRealtimeTranscriptionService(
            NullLogger<SystemSpeechRealtimeTranscriptionService>.Instance);
        var failureSignal = new TaskCompletionSource<TranscriptionError>(TaskCreationOptions.RunContinuationsAsynchronously);

        service.TranscriptionFailed += error => failureSignal.TrySetResult(error);

        try
        {
            await service.StartSessionAsync(
                new TranscriptionOptions(
                    SessionId: Guid.NewGuid().ToString("D"),
                    SampleRateHz: 16000,
                    Channels: 1,
                    BitsPerSample: 16,
                    SelectedDeviceId: "test-device",
                    SelectedDeviceName: "Test Device",
                    Language: "en-US"),
                CancellationToken.None);
        }
        catch (NotSupportedException)
        {
            return;
        }
        catch (InvalidOperationException)
        {
            return;
        }

        await service.SendAudioAsync(new byte[3200], CancellationToken.None);
        await Task.Delay(300);

        var failureMessage = "The recognizer should not fail immediately after session startup.";
        if (failureSignal.Task.IsCompletedSuccessfully)
        {
            failureMessage = (await failureSignal.Task).Message;
        }

        Assert.False(failureSignal.Task.IsCompleted, failureMessage);

        await service.StopSessionAsync(CancellationToken.None);
    }
}
