using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using Microsoft.Extensions.Logging;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed class SystemSpeechRealtimeTranscriptionService : IRealtimeTranscriptionService, IDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RecognizerInitialSilenceTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RecognizerBabbleTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RecognizerEndSilenceTimeout = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan RecognizerEndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(900);

    private readonly ILogger<SystemSpeechRealtimeTranscriptionService> _logger;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);

    private SpeechRecognitionEngine? _recognizer;
    private ProducerConsumerAudioStream? _audioStream;
    private TaskCompletionSource<bool>? _recognitionCompletedSource;
    private TranscriptionOptions? _currentOptions;
    private DateTimeOffset? _currentUtteranceStartedAt;
    private string _lastPartialText = string.Empty;
    private bool _sessionActive;
    private bool _stopRequested;
    private bool _disposed;

    public SystemSpeechRealtimeTranscriptionService(ILogger<SystemSpeechRealtimeTranscriptionService> logger)
    {
        _logger = logger;
    }

    public event Action<TranscriptionSegment>? PartialTranscriptReceived;

    public event Action<TranscriptionSegment>? FinalTranscriptReceived;

    public event Action<TranscriptionError>? TranscriptionFailed;

    public string ProviderDisplayName => "Windows speech recognition";

    public async Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);

        try
        {
            ThrowIfDisposed();

            if (_sessionActive)
            {
                await StopSessionCoreAsync(CancellationToken.None);
            }

            ValidateAudioFormat(options);

            var recognizerInfo = SelectRecognizer(options.Language);
            var audioStream = new ProducerConsumerAudioStream();
            var recognizer = new SpeechRecognitionEngine(recognizerInfo.Culture);
            var recognitionCompletedSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            recognizer.LoadGrammar(new DictationGrammar());
            ConfigureRecognizerTimeouts(recognizer);
            recognizer.SetInputToAudioStream(
                audioStream,
                new SpeechAudioFormatInfo(options.SampleRateHz, AudioBitsPerSample.Sixteen, AudioChannel.Mono));

            _recognitionCompletedSource = recognitionCompletedSource;
            _audioStream = audioStream;
            _recognizer = recognizer;
            _currentOptions = options;
            _currentUtteranceStartedAt = null;
            _lastPartialText = string.Empty;
            _stopRequested = false;
            _sessionActive = true;

            AttachRecognizerEvents(recognizer);
            // The recognizer available on this machine rejects the continuous
            // reco state used by RecognizeMode.Multiple. Run a single async
            // recognition operation at a time and restart after normal completions.
            StartRecognitionOperation(recognizer);

            _logger.LogInformation(
                "Started Windows speech recognition session. SessionId={SessionId}, DeviceId={DeviceId}, DeviceName={DeviceName}, RequestedLanguage={RequestedLanguage}, RecognizerCulture={RecognizerCulture}",
                options.SessionId,
                options.SelectedDeviceId,
                options.SelectedDeviceName,
                options.Language,
                recognizerInfo.Culture.Name);
        }
        catch (Exception exception)
        {
            CleanupActiveSession();
            _logger.LogError(exception, "Starting Windows speech recognition failed. SessionId={SessionId}", options.SessionId);
            var startFailureMessage = exception switch
            {
                InvalidOperationException => exception.Message,
                NotSupportedException => "Windows speech recognition could not start because the live audio stream was rejected by the speech engine.",
                _ => "Windows speech recognition could not start. Review the local logs for non-sensitive diagnostics."
            };
            EmitProviderFailure(
                startFailureMessage,
                isRecoverable: false,
                providerStatusCode: null);
            throw;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public async Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ProducerConsumerAudioStream? audioStream;

        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();

            if (!_sessionActive || _audioStream is null)
            {
                var error = new TranscriptionError(
                    "Windows speech recognition was not started before audio was sent.",
                    IsRecoverable: false,
                    ProviderStatusCode: null);
                TranscriptionFailed?.Invoke(error);
                throw new InvalidOperationException(error.Message);
            }

            audioStream = _audioStream;
        }
        finally
        {
            _sessionLock.Release();
        }

        audioStream.Write(audio.Span);
    }

    public async Task StopSessionAsync(CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);

        try
        {
            await StopSessionCoreAsync(cancellationToken);
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sessionLock.Wait();
        try
        {
            CleanupActiveSession();
        }
        finally
        {
            _sessionLock.Release();
            _sessionLock.Dispose();
        }
    }

    private async Task StopSessionCoreAsync(CancellationToken cancellationToken)
    {
        if (!_sessionActive && _recognizer is null && _audioStream is null)
        {
            return;
        }

        var recognizer = _recognizer;
        var audioStream = _audioStream;
        var recognitionCompletedSource = _recognitionCompletedSource;
        var sessionId = _currentOptions?.SessionId ?? "Unknown";

        _stopRequested = true;
        audioStream?.Complete();

        if (recognizer is not null)
        {
            try
            {
                recognizer.RecognizeAsyncCancel();
            }
            catch (InvalidOperationException)
            {
                // The recognizer may already be idle between single-operation restarts.
            }

            if (recognitionCompletedSource is not null)
            {
                try
                {
                    await recognitionCompletedSource.Task.WaitAsync(StopTimeout, cancellationToken);
                }
                catch (TimeoutException)
                {
                    _logger.LogWarning(
                        "Timed out while stopping Windows speech recognition. SessionId={SessionId}",
                        sessionId);
                    recognizer.RecognizeAsyncCancel();
                }
            }
        }

        _logger.LogInformation("Stopped Windows speech recognition session. SessionId={SessionId}", sessionId);
        CleanupActiveSession();
    }

    private RecognizerInfo SelectRecognizer(string requestedLanguage)
    {
        var installedRecognizers = SpeechRecognitionEngine.InstalledRecognizers();
        if (installedRecognizers.Count == 0)
        {
            throw new InvalidOperationException("No Windows speech recognizers are installed.");
        }

        var languageCandidates = new[]
        {
            requestedLanguage,
            CultureInfo.CurrentUICulture.Name,
            CultureInfo.CurrentCulture.Name
        };

        foreach (var candidate in languageCandidates.Where(candidate => !string.IsNullOrWhiteSpace(candidate)))
        {
            var recognizer = installedRecognizers.FirstOrDefault(installed =>
                string.Equals(installed.Culture.Name, candidate, StringComparison.OrdinalIgnoreCase));

            if (recognizer is not null)
            {
                return recognizer;
            }
        }

        var fallbackRecognizer = installedRecognizers[0];
        _logger.LogWarning(
            "No Windows speech recognizer matched the requested language. RequestedLanguage={RequestedLanguage}, FallbackLanguage={FallbackLanguage}",
            requestedLanguage,
            fallbackRecognizer.Culture.Name);
        return fallbackRecognizer;
    }

    private static void ValidateAudioFormat(TranscriptionOptions options)
    {
        if (options.Channels != 1 || options.BitsPerSample != 16)
        {
            throw new InvalidOperationException("Windows speech recognition requires normalized 16-bit mono PCM input.");
        }
    }

    private static void ConfigureRecognizerTimeouts(SpeechRecognitionEngine recognizer)
    {
        recognizer.InitialSilenceTimeout = RecognizerInitialSilenceTimeout;
        recognizer.BabbleTimeout = RecognizerBabbleTimeout;
        recognizer.EndSilenceTimeout = RecognizerEndSilenceTimeout;
        recognizer.EndSilenceTimeoutAmbiguous = RecognizerEndSilenceTimeoutAmbiguous;
    }

    private void StartRecognitionOperation(SpeechRecognitionEngine recognizer)
    {
        recognizer.RecognizeAsync();
    }

    private void AttachRecognizerEvents(SpeechRecognitionEngine recognizer)
    {
        recognizer.SpeechHypothesized += OnSpeechHypothesized;
        recognizer.SpeechRecognized += OnSpeechRecognized;
        recognizer.SpeechRecognitionRejected += OnSpeechRecognitionRejected;
        recognizer.AudioSignalProblemOccurred += OnAudioSignalProblemOccurred;
        recognizer.RecognizeCompleted += OnRecognizeCompleted;
    }

    private void DetachRecognizerEvents(SpeechRecognitionEngine recognizer)
    {
        recognizer.SpeechHypothesized -= OnSpeechHypothesized;
        recognizer.SpeechRecognized -= OnSpeechRecognized;
        recognizer.SpeechRecognitionRejected -= OnSpeechRecognitionRejected;
        recognizer.AudioSignalProblemOccurred -= OnAudioSignalProblemOccurred;
        recognizer.RecognizeCompleted -= OnRecognizeCompleted;
    }

    private void OnSpeechHypothesized(object? sender, SpeechHypothesizedEventArgs e)
    {
        if (!_sessionActive)
        {
            return;
        }

        var text = e.Result?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) || string.Equals(text, _lastPartialText, StringComparison.Ordinal))
        {
            return;
        }

        _currentUtteranceStartedAt ??= DateTimeOffset.UtcNow;
        _lastPartialText = text;

        PartialTranscriptReceived?.Invoke(new TranscriptionSegment(
            text,
            IsFinal: false,
            _currentUtteranceStartedAt.Value,
            DateTimeOffset.UtcNow,
            Confidence: null));
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (!_sessionActive)
        {
            return;
        }

        var text = e.Result?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var receivedAt = DateTimeOffset.UtcNow;
        var startedAt = _currentUtteranceStartedAt ?? receivedAt;
        _currentUtteranceStartedAt = null;
        _lastPartialText = string.Empty;

        FinalTranscriptReceived?.Invoke(new TranscriptionSegment(
            text,
            IsFinal: true,
            startedAt,
            receivedAt,
            e.Result?.Confidence));
    }

    private void OnSpeechRecognitionRejected(object? sender, SpeechRecognitionRejectedEventArgs e)
    {
        if (!_sessionActive)
        {
            return;
        }

        _logger.LogDebug(
            "Windows speech recognition rejected an utterance. SessionId={SessionId}, Confidence={Confidence}",
            _currentOptions?.SessionId ?? "Unknown",
            e.Result?.Confidence);

        _currentUtteranceStartedAt = null;
        _lastPartialText = string.Empty;
    }

    private void OnAudioSignalProblemOccurred(object? sender, AudioSignalProblemOccurredEventArgs e)
    {
        if (!_sessionActive)
        {
            return;
        }

        _logger.LogDebug(
            "Windows speech recognition reported an audio signal condition. SessionId={SessionId}, Problem={Problem}, Duration={Duration}",
            _currentOptions?.SessionId ?? "Unknown",
            e.AudioSignalProblem,
            e.AudioLevel);
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        if (!_sessionActive || _stopRequested)
        {
            _recognitionCompletedSource?.TrySetResult(true);
            return;
        }

        if (e.Error is not null)
        {
            _logger.LogWarning(
                e.Error,
                "Windows speech recognition completed with an error. SessionId={SessionId}",
                _currentOptions?.SessionId ?? "Unknown");
            EmitProviderFailure(
                "Windows speech recognition stopped unexpectedly. Some audio may not have been transcribed.",
                isRecoverable: false,
                providerStatusCode: null);
            return;
        }

        if (e.InputStreamEnded)
        {
            _logger.LogWarning(
                "Windows speech recognition input stream ended unexpectedly. SessionId={SessionId}",
                _currentOptions?.SessionId ?? "Unknown");
            EmitProviderFailure(
                "Windows speech recognition lost the live audio stream. Start the session again.",
                isRecoverable: false,
                providerStatusCode: null);
            return;
        }

        try
        {
            if (sender is SpeechRecognitionEngine recognizer)
            {
                StartRecognitionOperation(recognizer);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Restarting the next Windows speech recognition operation failed. SessionId={SessionId}",
                _currentOptions?.SessionId ?? "Unknown");
            EmitProviderFailure(
                "Windows speech recognition could not continue listening after the previous phrase completed.",
                isRecoverable: false,
                providerStatusCode: null);
        }
    }

    private void EmitProviderFailure(string message, bool isRecoverable, string? providerStatusCode)
    {
        TranscriptionFailed?.Invoke(new TranscriptionError(
            message,
            IsRecoverable: isRecoverable,
            ProviderStatusCode: providerStatusCode));
    }

    private void CleanupActiveSession()
    {
        var recognizer = _recognizer;
        var audioStream = _audioStream;

        _sessionActive = false;
        _stopRequested = false;
        _currentOptions = null;
        _currentUtteranceStartedAt = null;
        _lastPartialText = string.Empty;
        _recognitionCompletedSource = null;
        _recognizer = null;
        _audioStream = null;

        if (recognizer is not null)
        {
            DetachRecognizerEvents(recognizer);
            recognizer.Dispose();
        }

        audioStream?.Dispose();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
