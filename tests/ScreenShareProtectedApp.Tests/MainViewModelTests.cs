using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Assistance;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;
using ScreenShareProtectedApp.Desktop.Security;
using ScreenShareProtectedApp.Desktop.Services;
using ScreenShareProtectedApp.Desktop.ViewModels;

namespace ScreenShareProtectedApp.Tests;

public sealed class MainViewModelTests
{
    [Fact]
    public void SuccessfulProtectionResult_RevealsProtectedContent()
    {
        var viewModel = CreateViewModel();
        var result = CaptureProtectionResult.Verified(
            DisplayAffinity.ExcludeFromCapture,
            DisplayAffinity.ExcludeFromCapture,
            0x99,
            "Windows 11 (10.0.22621.0)");

        viewModel.ApplyProtectionResult(result);

        Assert.True(viewModel.IsProtectedContentVisible);
        Assert.False(viewModel.IsErrorVisible);
        Assert.Equal("Protection verified", viewModel.ProtectionStatus);
    }

    [Fact]
    public void DisabledProtection_InDevelopmentMode_ShowsExplicitStatus()
    {
        var viewModel = CreateViewModel();
        var result = CaptureProtectionResult.Verified(
            DisplayAffinity.None,
            DisplayAffinity.None,
            0x44,
            "Windows 11 (10.0.22621.0)");

        viewModel.ApplyProtectionResult(result);

        Assert.True(viewModel.IsProtectedContentVisible);
        Assert.Equal("Protection disabled for development", viewModel.ProtectionStatus);
    }

    [Fact]
    public void FailedProtectionResult_TriggersFailClosedState()
    {
        var viewModel = CreateViewModel();
        var result = CaptureProtectionResult.Failure(
            DisplayAffinity.ExcludeFromCapture,
            DisplayAffinity.None,
            87,
            "Verification failed.",
            0x55,
            "Windows 10 version 2004 or later (10.0.19045.0)");

        viewModel.ApplyProtectionResult(result);

        Assert.False(viewModel.IsProtectedContentVisible);
        Assert.True(viewModel.IsErrorVisible);
        Assert.Equal("Protection failed closed", viewModel.ProtectionStatus);
    }

    [Fact]
    public async Task PartialTranscript_IsReplacedByFinalTranscript()
    {
        var transcriptionService = new FakeSystemAudioTranscriptionService();
        var viewModel = CreateViewModel(transcriptionService);

        transcriptionService.PublishPartial(new TranscriptionSegment(
            "How can I config...",
            IsFinal: false,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Confidence: null));

        await WaitForUiWorkAsync();

        Assert.Equal("How can I config...", viewModel.CurrentPartialTranscript);
        Assert.False(viewModel.HasTranscriptHistory);

        transcriptionService.PublishFinal(new TranscriptionSegment(
            "How can I configure Azure App Service?",
            IsFinal: true,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Confidence: 0.94));

        await WaitForUiWorkAsync();

        Assert.False(viewModel.HasCurrentPartialTranscript);
        Assert.True(viewModel.HasTranscriptHistory);
        Assert.Single(viewModel.FinalTranscriptSegments);
        Assert.Equal("How can I configure Azure App Service?", viewModel.FinalTranscriptSegments[0].Text);
    }

    [Fact]
    public void ClearTranscript_RemovesPartialAndFinalHistory()
    {
        var transcriptionService = new FakeSystemAudioTranscriptionService();
        var viewModel = CreateViewModel(transcriptionService);

        transcriptionService.PublishPartial(new TranscriptionSegment(
            "Testing partial",
            IsFinal: false,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Confidence: null));
        transcriptionService.PublishFinal(new TranscriptionSegment(
            "Testing final",
            IsFinal: true,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Confidence: null));

        viewModel.ClearTranscript();

        Assert.False(viewModel.HasCurrentPartialTranscript);
        Assert.False(viewModel.HasTranscriptHistory);
        Assert.Empty(viewModel.FinalTranscriptSegments);
    }

    [Fact]
    public async Task FinalTranscriptSegments_WithinPauseThreshold_AreMergedIntoOneParagraph()
    {
        var transcriptionService = new FakeSystemAudioTranscriptionService();
        var viewModel = CreateViewModel(transcriptionService);
        var startedAt = DateTimeOffset.UtcNow;

        transcriptionService.PublishFinal(new TranscriptionSegment(
            "First line",
            IsFinal: true,
            startedAt,
            startedAt.AddSeconds(2),
            Confidence: 0.81));
        transcriptionService.PublishFinal(new TranscriptionSegment(
            "second line",
            IsFinal: true,
            startedAt.AddSeconds(5),
            startedAt.AddSeconds(7),
            Confidence: 0.87));

        await WaitForUiWorkAsync();

        Assert.Single(viewModel.FinalTranscriptSegments);
        Assert.Equal("First line second line", viewModel.FinalTranscriptSegments[0].Text);
    }

    [Fact]
    public async Task FinalTranscriptSegments_AfterLongPause_StartNewParagraph()
    {
        var transcriptionService = new FakeSystemAudioTranscriptionService();
        var viewModel = CreateViewModel(transcriptionService);
        var startedAt = DateTimeOffset.UtcNow;

        transcriptionService.PublishFinal(new TranscriptionSegment(
            "First paragraph",
            IsFinal: true,
            startedAt,
            startedAt.AddSeconds(2),
            Confidence: 0.84));
        transcriptionService.PublishFinal(new TranscriptionSegment(
            "Second paragraph",
            IsFinal: true,
            startedAt.AddSeconds(13),
            startedAt.AddSeconds(15),
            Confidence: 0.88));

        await WaitForUiWorkAsync();

        Assert.Equal(2, viewModel.FinalTranscriptSegments.Count);
        Assert.Equal("First paragraph", viewModel.FinalTranscriptSegments[0].Text);
        Assert.Equal("Second paragraph", viewModel.FinalTranscriptSegments[1].Text);
    }

    [Fact]
    public async Task StartSystemAudioTranscriptionAsync_SurfacesSafeInvalidOperationMessage()
    {
        var transcriptionService = new FakeSystemAudioTranscriptionService
        {
            StartException = new InvalidOperationException("No Windows speech recognizers are installed.")
        };
        var viewModel = CreateViewModel(transcriptionService);

        viewModel.ApplyProtectionResult(CaptureProtectionResult.Verified(
            DisplayAffinity.ExcludeFromCapture,
            DisplayAffinity.ExcludeFromCapture,
            0x99,
            "Windows 11 (10.0.22621.0)"));
        viewModel.HasAcknowledgedSystemAudioConsent = true;
        await viewModel.InitializeSystemAudioAsync(CancellationToken.None);

        await viewModel.StartSystemAudioTranscriptionAsync(CancellationToken.None);

        Assert.Equal("No Windows speech recognizers are installed.", viewModel.SystemAudioErrorMessage);
    }

    [Fact]
    public async Task DetectedQuestionAndSuggestedAnswer_AreSurfacedToTheProtectedUi()
    {
        var coordinator = new FakeAnswerCoordinator();
        var viewModel = CreateViewModel(answerCoordinator: coordinator);

        coordinator.RaiseQuestionDetected("what is your experience with azure?");
        coordinator.RaiseStateChanged(AnswerGenerationState.Generating, null);
        await WaitForUiWorkAsync();

        Assert.Equal("what is your experience with azure?", viewModel.DetectedClientQuestion);
        Assert.True(viewModel.IsAnswerGenerating);
        Assert.False(viewModel.CanRegenerateAnswer);

        var suggestion = new AnswerSuggestion(
            "what is your experience with azure?",
            "- Three years shipping App Service and Functions workloads\n- Owned the CI/CD pipeline end to end",
            ["Three years shipping App Service and Functions workloads", "Owned the CI/CD pipeline end to end"],
            "test-model",
            DateTimeOffset.UtcNow.AddSeconds(-1),
            DateTimeOffset.UtcNow);

        coordinator.RaiseSuggestionReady(suggestion);
        coordinator.RaiseStateChanged(AnswerGenerationState.Ready, null);
        await WaitForUiWorkAsync();

        Assert.False(viewModel.IsAnswerGenerating);
        Assert.True(viewModel.HasCurrentAnswer);
        Assert.Equal(2, viewModel.CurrentAnswerBullets.Count);
        Assert.True(viewModel.HasAnswerHistory);
        Assert.True(viewModel.CanRegenerateAnswer);
    }

    [Fact]
    public async Task AnswerFailure_ShowsSafeErrorWithoutRevealingTranscript()
    {
        var coordinator = new FakeAnswerCoordinator();
        var viewModel = CreateViewModel(answerCoordinator: coordinator);

        coordinator.RaiseStateChanged(AnswerGenerationState.Error, "Groq rate-limited the request.");
        await WaitForUiWorkAsync();

        Assert.True(viewModel.IsAnswerErrorVisible);
        Assert.Equal("Groq rate-limited the request.", viewModel.AnswerErrorMessage);
        Assert.False(viewModel.IsAnswerGenerating);
    }

    [Fact]
    public async Task ClearAnswers_ResetsCoordinatorAndUiState()
    {
        var coordinator = new FakeAnswerCoordinator();
        var viewModel = CreateViewModel(answerCoordinator: coordinator);

        coordinator.RaiseQuestionDetected("how would you scale this?");
        coordinator.RaiseSuggestionReady(new AnswerSuggestion(
            "how would you scale this?",
            "- Shard by tenant",
            ["Shard by tenant"],
            "test-model",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow));
        await WaitForUiWorkAsync();

        viewModel.ClearAnswers();

        Assert.Equal(1, coordinator.ResetCallCount);
        Assert.False(viewModel.HasDetectedClientQuestion);
        Assert.False(viewModel.HasCurrentAnswer);
        Assert.False(viewModel.HasAnswerHistory);
    }

    [Fact]
    public void UnconfiguredAnswerProvider_DisablesRegenerateAndExplainsWhy()
    {
        var coordinator = new FakeAnswerCoordinator { IsConfigured = false };
        var viewModel = CreateViewModel(answerCoordinator: coordinator);

        Assert.False(viewModel.IsAnswerAssistConfigured);
        Assert.False(viewModel.CanRegenerateAnswer);
        Assert.Contains("Groq API key", viewModel.AnswerStatusText, StringComparison.OrdinalIgnoreCase);
    }

    private static MainViewModel CreateViewModel(
        FakeSystemAudioTranscriptionService? transcriptionService = null,
        FakeAnswerCoordinator? answerCoordinator = null)
    {
        return new MainViewModel(
            new OperatingSystemService(),
            Options.Create(new ApplicationOptions
            {
                Mode = AppMode.Development,
                AllowProtectionDisable = true,
                AllowUnprotectedTestWindow = true,
                BlockClipboardCommands = true
            }),
            Options.Create(new SystemAudioTranscriptionOptions
            {
                TranscriptParagraphPauseThresholdSeconds = 10
            }),
            new SessionContext(),
            new FakeAudioDeviceService(),
            transcriptionService ?? new FakeSystemAudioTranscriptionService(),
            answerCoordinator ?? new FakeAnswerCoordinator(),
            NullLogger<MainViewModel>.Instance);
    }

    private static async Task WaitForUiWorkAsync()
    {
        await Task.Delay(25);
    }

    private sealed class FakeAnswerCoordinator : IClientQuestionAnswerCoordinator
    {
        public event Action<AnswerGenerationState, string?>? StateChanged;

        public event Action<string>? QuestionDetected;

        public event Action<AnswerSuggestion>? SuggestionReady;

        public bool IsConfigured { get; set; } = true;

        public bool AutoAnswerEnabled { get; set; } = true;

        public string ProviderDisplayName => "Test answer provider";

        public string ModelName => "test-model";

        public AnswerGenerationState State { get; private set; } = AnswerGenerationState.Idle;

        public string? LastQuestion { get; private set; }

        public int ResetCallCount { get; private set; }

        public int RegenerateCallCount { get; private set; }

        public Task RegenerateAsync(CancellationToken cancellationToken)
        {
            RegenerateCallCount++;
            return Task.CompletedTask;
        }

        public void Reset()
        {
            ResetCallCount++;
            LastQuestion = null;
            State = AnswerGenerationState.Idle;
        }

        public void RaiseQuestionDetected(string question)
        {
            LastQuestion = question;
            QuestionDetected?.Invoke(question);
        }

        public void RaiseSuggestionReady(AnswerSuggestion suggestion)
        {
            SuggestionReady?.Invoke(suggestion);
        }

        public void RaiseStateChanged(AnswerGenerationState state, string? errorMessage)
        {
            State = state;
            StateChanged?.Invoke(state, errorMessage);
        }
    }

    private sealed class FakeAudioDeviceService : IAudioDeviceService
    {
        public Task<IReadOnlyList<AudioOutputDevice>> GetOutputDevicesAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<AudioOutputDevice> devices =
            [
                new AudioOutputDevice("default", "Speakers", IsDefault: true)
            ];

            return Task.FromResult(devices);
        }

        public Task<string?> GetDefaultOutputDeviceIdAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<string?>("default");
        }
    }

    private sealed class FakeSystemAudioTranscriptionService : ISystemAudioTranscriptionService
    {
        public event Action<SystemAudioTranscriptionStatus>? StatusChanged;

        public event Action<TranscriptionSegment>? PartialTranscriptReceived;

        public event Action<TranscriptionSegment>? FinalTranscriptReceived;

        public bool IsRunning { get; private set; }

        public Exception? StartException { get; set; }

        public SystemAudioTranscriptionStatus CurrentStatus { get; private set; } = new(
            AudioCaptureState.Idle,
            TranscriptionState.Idle,
            "Test provider",
            SessionId: null,
            DeviceId: null,
            DeviceName: null,
            StartedAt: null,
            CaptureStatusText: "Idle",
            ConnectionStatusText: "Idle",
            ErrorMessage: null,
            AudioMayBeMissing: false,
            SourceFormatDescription: null,
            NormalizedFormatDescription: "16 kHz, PCM 16-bit, mono");

        public Task StartAsync(AudioOutputDevice device, CancellationToken cancellationToken)
        {
            if (StartException is not null)
            {
                throw StartException;
            }

            IsRunning = true;
            CurrentStatus = CurrentStatus with
            {
                CaptureStatusText = "Listening to system audio",
                ConnectionStatusText = "Connected",
                StartedAt = DateTimeOffset.UtcNow,
                DeviceId = device.DeviceId,
                DeviceName = device.FriendlyName,
                CaptureState = AudioCaptureState.Capturing,
                TranscriptionState = TranscriptionState.Listening
            };
            StatusChanged?.Invoke(CurrentStatus);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            IsRunning = false;
            CurrentStatus = CurrentStatus with
            {
                CaptureStatusText = "Stopped",
                ConnectionStatusText = "Stopped",
                CaptureState = AudioCaptureState.Stopped,
                TranscriptionState = TranscriptionState.Stopped
            };
            StatusChanged?.Invoke(CurrentStatus);
            return Task.CompletedTask;
        }

        public void PublishPartial(TranscriptionSegment segment)
        {
            PartialTranscriptReceived?.Invoke(segment);
        }

        public void PublishFinal(TranscriptionSegment segment)
        {
            FinalTranscriptReceived?.Invoke(segment);
        }
    }
}
