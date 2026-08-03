using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

public sealed class VoskRealtimeTranscriptionServiceTests
{
    [Fact]
    public async Task StartSessionAsync_StartsWithConfiguredModel_WithoutImmediateFailure()
    {
        var modelPath = GetModelPath();
        if (!Directory.Exists(modelPath))
        {
            return;
        }

        using var service = new VoskRealtimeTranscriptionService(
            Options.Create(new SystemAudioTranscriptionOptions
            {
                Provider = "Vosk",
                ModelPath = modelPath
            }),
            NullLogger<VoskRealtimeTranscriptionService>.Instance);

        var failureSignal = new TaskCompletionSource<TranscriptionError>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.TranscriptionFailed += error => failureSignal.TrySetResult(error);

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

        await service.SendAudioAsync(new byte[3200], CancellationToken.None);
        await Task.Delay(300);

        var failureMessage = "The offline recognizer should not fail immediately after session startup.";
        if (failureSignal.Task.IsCompletedSuccessfully)
        {
            failureMessage = (await failureSignal.Task).Message;
        }

        Assert.False(failureSignal.Task.IsCompleted, failureMessage);

        await service.StopSessionAsync(CancellationToken.None);
    }

    private static string GetModelPath()
    {
        var modelsRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "..",
            "assets",
            "models"));

        var preferredPaths = new[]
        {
            Path.Combine(modelsRoot, "vosk-model-en-us-0.22-lgraph"),
            Path.Combine(modelsRoot, "vosk-model-small-en-us-0.15")
        };

        return preferredPaths.FirstOrDefault(Directory.Exists) ?? preferredPaths[0];
    }
}
