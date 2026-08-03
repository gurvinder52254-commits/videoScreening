using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Configuration;
using Vosk;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

public sealed class VoskRealtimeTranscriptionService : IRealtimeTranscriptionService, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] RequiredModelDirectories = ["am", "conf", "graph"];

    private readonly ILogger<VoskRealtimeTranscriptionService> _logger;
    private readonly SystemAudioTranscriptionOptions _options;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);

    private Model? _model;
    private string? _loadedModelPath;
    private VoskRecognizer? _recognizer;
    private TranscriptionOptions? _currentOptions;
    private DateTimeOffset? _currentUtteranceStartedAt;
    private string _lastPartialText = string.Empty;
    private bool _sessionActive;
    private bool _disposed;

    public VoskRealtimeTranscriptionService(
        IOptions<SystemAudioTranscriptionOptions> options,
        ILogger<VoskRealtimeTranscriptionService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public event Action<TranscriptionSegment>? PartialTranscriptReceived;

    public event Action<TranscriptionSegment>? FinalTranscriptReceived;

    public event Action<TranscriptionError>? TranscriptionFailed;

    public string ProviderDisplayName => "Offline speech recognition";

    public async Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);

        try
        {
            ThrowIfDisposed();

            if (_sessionActive)
            {
                StopSessionCore();
            }

            ValidateAudioFormat(options);

            Vosk.Vosk.SetLogLevel(-1);

            var resolvedModelPath = ResolveModelPath(_options.ModelPath);
            var model = await EnsureModelLoadedAsync(resolvedModelPath, cancellationToken);
            var recognizer = await Task.Run(() => CreateRecognizer(model, options.SampleRateHz), cancellationToken);

            _recognizer = recognizer;
            _currentOptions = options;
            _currentUtteranceStartedAt = null;
            _lastPartialText = string.Empty;
            _sessionActive = true;

            _logger.LogInformation(
                "Started offline speech-recognition session. SessionId={SessionId}, DeviceId={DeviceId}, DeviceName={DeviceName}, RequestedLanguage={RequestedLanguage}, ModelPath={ModelPath}",
                options.SessionId,
                options.SelectedDeviceId,
                options.SelectedDeviceName,
                options.Language,
                resolvedModelPath);
        }
        catch (Exception exception)
        {
            CleanupRecognizer();
            _logger.LogError(
                exception,
                "Starting offline speech recognition failed. SessionId={SessionId}",
                options.SessionId);

            var message = exception is InvalidOperationException or DirectoryNotFoundException
                ? exception.Message
                : "Offline speech recognition could not start. Review the local logs for non-sensitive diagnostics.";

            EmitProviderFailure(message, isRecoverable: false, providerStatusCode: null);
            throw;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public async Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);

        try
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            if (!_sessionActive || _recognizer is null)
            {
                var error = new TranscriptionError(
                    "Offline speech recognition was not started before audio was sent.",
                    IsRecoverable: false,
                    ProviderStatusCode: null);
                TranscriptionFailed?.Invoke(error);
                throw new InvalidOperationException(error.Message);
            }

            var receivedAt = DateTimeOffset.UtcNow;
            var buffer = audio.ToArray();
            var producedFinalResult = _recognizer.AcceptWaveform(buffer, buffer.Length);

            if (producedFinalResult)
            {
                PublishFinalResult(_recognizer.Result(), receivedAt);
                return;
            }

            PublishPartialResult(_recognizer.PartialResult(), receivedAt);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Offline speech recognition rejected an audio chunk. SessionId={SessionId}",
                _currentOptions?.SessionId ?? "Unknown");

            EmitProviderFailure(
                "Offline speech recognition stopped unexpectedly. Some audio may not have been transcribed.",
                isRecoverable: false,
                providerStatusCode: null);
            throw;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public async Task StopSessionAsync(CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);

        try
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            StopSessionCore();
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
            StopSessionCore();
            _model?.Dispose();
            _model = null;
            _loadedModelPath = null;
        }
        finally
        {
            _sessionLock.Release();
            _sessionLock.Dispose();
        }
    }

    private async Task<Model> EnsureModelLoadedAsync(string resolvedModelPath, CancellationToken cancellationToken)
    {
        if (_model is not null &&
            string.Equals(_loadedModelPath, resolvedModelPath, StringComparison.OrdinalIgnoreCase))
        {
            return _model;
        }

        _model?.Dispose();
        _model = null;
        _loadedModelPath = null;

        var model = await Task.Run(() => new Model(resolvedModelPath), cancellationToken);
        _model = model;
        _loadedModelPath = resolvedModelPath;
        return model;
    }

    private void StopSessionCore()
    {
        if (!_sessionActive && _recognizer is null)
        {
            return;
        }

        var sessionId = _currentOptions?.SessionId ?? "Unknown";

        try
        {
            if (_recognizer is not null)
            {
                PublishFinalResult(_recognizer.FinalResult(), DateTimeOffset.UtcNow);
            }
        }
        catch (Exception exception)
        {
            _logger.LogDebug(
                exception,
                "Flushing the final offline speech-recognition result raised an exception. SessionId={SessionId}",
                sessionId);
        }

        CleanupRecognizer();
        _logger.LogInformation("Stopped offline speech-recognition session. SessionId={SessionId}", sessionId);
    }

    private void PublishPartialResult(string json, DateTimeOffset receivedAt)
    {
        var partial = ParseTranscript(json, isPartial: true);
        var text = partial?.Partial?.Trim();

        if (string.IsNullOrWhiteSpace(text) ||
            string.Equals(text, _lastPartialText, StringComparison.Ordinal))
        {
            return;
        }

        _currentUtteranceStartedAt ??= receivedAt;
        _lastPartialText = text;

        PartialTranscriptReceived?.Invoke(new TranscriptionSegment(
            text,
            IsFinal: false,
            _currentUtteranceStartedAt.Value,
            receivedAt,
            Confidence: null));
    }

    private void PublishFinalResult(string json, DateTimeOffset receivedAt)
    {
        var final = ParseTranscript(json, isPartial: false);
        var text = final?.Text?.Trim();
        double? confidence = final?.Results is { Count: > 0 }
            ? final.Results.Average(result => result.Confidence)
            : null;
        var startedAt = _currentUtteranceStartedAt ?? receivedAt;

        _currentUtteranceStartedAt = null;
        _lastPartialText = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        FinalTranscriptReceived?.Invoke(new TranscriptionSegment(
            text,
            IsFinal: true,
            startedAt,
            receivedAt,
            confidence));
    }

    private static TranscriptPayload? ParseTranscript(string json, bool isPartial)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TranscriptPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return isPartial
                ? new TranscriptPayload { Partial = string.Empty }
                : new TranscriptPayload { Text = string.Empty };
        }
    }

    private static void ValidateAudioFormat(TranscriptionOptions options)
    {
        if (options.Channels != 1 || options.BitsPerSample != 16)
        {
            throw new InvalidOperationException("Offline speech recognition requires normalized 16-bit mono PCM input.");
        }
    }

    private static VoskRecognizer CreateRecognizer(Model model, int sampleRateHz)
    {
        var recognizer = new VoskRecognizer(model, sampleRateHz);
        recognizer.SetMaxAlternatives(0);
        recognizer.SetWords(true);
        return recognizer;
    }

    private static string ResolveModelPath(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException("Offline speech recognition is not configured with a model path.");
        }

        var candidatePaths = new List<string>();

        if (Path.IsPathRooted(configuredPath))
        {
            candidatePaths.Add(configuredPath);
        }
        else
        {
            candidatePaths.Add(Path.Combine(AppContext.BaseDirectory, configuredPath));
            candidatePaths.Add(Path.Combine(Directory.GetCurrentDirectory(), configuredPath));

            var currentDirectory = new DirectoryInfo(AppContext.BaseDirectory);
            while (currentDirectory is not null)
            {
                candidatePaths.Add(Path.Combine(currentDirectory.FullName, configuredPath));
                currentDirectory = currentDirectory.Parent;
            }
        }

        foreach (var candidate in candidatePaths
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (HasValidModelLayout(candidate))
            {
                return candidate;
            }
        }

        var displayPath = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), configuredPath));

        throw new DirectoryNotFoundException(
            $"Offline speech model files were not found at '{displayPath}'. Download and extract the Vosk model before starting transcription.");
    }

    private static bool HasValidModelLayout(string candidatePath)
    {
        if (!Directory.Exists(candidatePath))
        {
            return false;
        }

        return RequiredModelDirectories.All(directoryName =>
            Directory.Exists(Path.Combine(candidatePath, directoryName)));
    }

    private void CleanupRecognizer()
    {
        _recognizer?.Dispose();
        _recognizer = null;
        _currentOptions = null;
        _currentUtteranceStartedAt = null;
        _lastPartialText = string.Empty;
        _sessionActive = false;
    }

    private void EmitProviderFailure(string message, bool isRecoverable, string? providerStatusCode)
    {
        TranscriptionFailed?.Invoke(new TranscriptionError(
            message,
            IsRecoverable: isRecoverable,
            ProviderStatusCode: providerStatusCode));
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private sealed class TranscriptPayload
    {
        [JsonPropertyName("partial")]
        public string? Partial { get; init; }

        [JsonPropertyName("text")]
        public string? Text { get; init; }

        [JsonPropertyName("result")]
        public IReadOnlyList<TranscriptWord>? Results { get; init; }
    }

    private sealed class TranscriptWord
    {
        [JsonPropertyName("conf")]
        public double Confidence { get; init; }
    }
}
