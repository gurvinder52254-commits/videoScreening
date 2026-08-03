using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

/// <summary>
/// Streams normalized loopback audio to Groq speech-to-text.
/// </summary>
/// <remarks>
/// Groq exposes speech-to-text as a request/response endpoint, not a persistent socket, so this provider
/// batches audio into windows and issues one request per window. Windows are cut at a detected pause where
/// possible so words are not split mid-utterance, with a hard ceiling for continuous speech. Because a
/// completed window is already a settled result, this provider emits final segments only and never partials.
/// </remarks>
public sealed class GroqWhisperRealtimeTranscriptionService
    : IRealtimeTranscriptionService, IDisposable, IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GroqOptions _groqOptions;
    private readonly SystemAudioTranscriptionOptions _audioOptions;
    private readonly ILogger<GroqWhisperRealtimeTranscriptionService> _logger;

    private readonly object _bufferLock = new();
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly ArrayBufferWriter<byte> _pendingWindow = new(64 * 1024);

    private Task _requestChain = Task.CompletedTask;
    private TranscriptionOptions? _currentOptions;
    private DateTimeOffset? _windowStartedAt;
    private bool _windowHasAudibleContent;
    private bool _sessionActive;
    private bool _disposed;

    public GroqWhisperRealtimeTranscriptionService(
        IHttpClientFactory httpClientFactory,
        IOptions<GroqOptions> groqOptions,
        IOptions<SystemAudioTranscriptionOptions> audioOptions,
        ILogger<GroqWhisperRealtimeTranscriptionService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _groqOptions = groqOptions.Value;
        _audioOptions = audioOptions.Value;
        _logger = logger;
    }

    // Required by IRealtimeTranscriptionService but intentionally never raised: a completed request window is
    // already a settled result, so this provider has no partial stage to report.
#pragma warning disable CS0067
    public event Action<TranscriptionSegment>? PartialTranscriptReceived;
#pragma warning restore CS0067

    public event Action<TranscriptionSegment>? FinalTranscriptReceived;

    public event Action<TranscriptionError>? TranscriptionFailed;

    public string ProviderDisplayName => "Groq Whisper";

    public Task StartSessionAsync(TranscriptionOptions options, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_groqOptions.HasApiKey)
        {
            var message =
                "The Groq API key is not configured. Set the SCREENSHAREPROTECTEDAPP_Groq__ApiKey environment " +
                "variable before starting Groq transcription.";
            EmitFailure(message, isRecoverable: false, providerStatusCode: null);
            throw new InvalidOperationException(message);
        }

        if (options.Channels != 1 || options.BitsPerSample != 16)
        {
            var message = "Groq transcription requires normalized 16-bit mono PCM input.";
            EmitFailure(message, isRecoverable: false, providerStatusCode: null);
            throw new InvalidOperationException(message);
        }

        lock (_bufferLock)
        {
            _pendingWindow.Clear();
            _windowStartedAt = null;
            _windowHasAudibleContent = false;
            _requestChain = Task.CompletedTask;
            _currentOptions = options;
            _sessionActive = true;
        }

        _logger.LogInformation(
            "Started Groq transcription session. SessionId={SessionId}, Model={Model}, DeviceName={DeviceName}, " +
            "WindowSeconds={WindowSeconds}, MaxWindowSeconds={MaxWindowSeconds}",
            options.SessionId,
            _groqOptions.TranscriptionModel,
            options.SelectedDeviceName,
            _groqOptions.WhisperWindowSeconds,
            _groqOptions.WhisperMaxWindowSeconds);

        return Task.CompletedTask;
    }

    public Task SendAudioAsync(ReadOnlyMemory<byte> audio, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_sessionActive)
        {
            var message = "Groq transcription was not started before audio was sent.";
            EmitFailure(message, isRecoverable: false, providerStatusCode: null);
            throw new InvalidOperationException(message);
        }

        var chunkIsAudible = PcmWavWriter.PeakAmplitude16(audio.Span) >= _audioOptions.SilenceThreshold;

        byte[]? windowToSend = null;
        DateTimeOffset windowStartedAt = default;

        lock (_bufferLock)
        {
            if (_pendingWindow.WrittenCount == 0)
            {
                _windowStartedAt = DateTimeOffset.UtcNow;
                _windowHasAudibleContent = false;
            }

            _pendingWindow.Write(audio.Span);
            _windowHasAudibleContent |= chunkIsAudible;

            var bufferedSeconds = BufferedSecondsUnlocked();
            var reachedMinimum = bufferedSeconds >= Math.Max(0.5d, _groqOptions.WhisperWindowSeconds);
            var reachedCeiling = bufferedSeconds >= Math.Max(1d, _groqOptions.WhisperMaxWindowSeconds);

            // Cut at a pause once the window is long enough, otherwise only at the hard ceiling.
            var shouldFlush = (reachedMinimum && !chunkIsAudible) || reachedCeiling;
            if (shouldFlush)
            {
                if (_windowHasAudibleContent)
                {
                    windowToSend = TakeWindowUnlocked(out windowStartedAt);
                }
                else
                {
                    // An entirely silent window would cost a billed request and return nothing, so it is
                    // discarded. This keeps an idle call free while still bounding buffered memory.
                    DiscardWindowUnlocked();
                }
            }
        }

        if (windowToSend is not null)
        {
            QueueTranscriptionRequest(windowToSend, windowStartedAt);
        }

        return Task.CompletedTask;
    }

    public async Task StopSessionAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        byte[]? finalWindow = null;
        DateTimeOffset windowStartedAt = default;
        Task chain;

        lock (_bufferLock)
        {
            _sessionActive = false;
            if (_pendingWindow.WrittenCount > 0 && _windowHasAudibleContent)
            {
                finalWindow = TakeWindowUnlocked(out windowStartedAt);
            }
            else
            {
                DiscardWindowUnlocked();
            }
        }

        if (finalWindow is not null)
        {
            QueueTranscriptionRequest(finalWindow, windowStartedAt);
        }

        lock (_bufferLock)
        {
            chain = _requestChain;
        }

        try
        {
            await chain.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "Stopped waiting for in-flight Groq transcription requests. SessionId={SessionId}",
                _currentOptions?.SessionId ?? "Unknown");
        }

        _logger.LogInformation(
            "Stopped Groq transcription session. SessionId={SessionId}",
            _currentOptions?.SessionId ?? "Unknown");

        _currentOptions = null;
    }

    public async ValueTask DisposeAsync()
    {
        Task? chain = MarkDisposed();
        if (chain is null)
        {
            return;
        }

        try
        {
            await chain;
        }
        catch
        {
            // Shutdown path: request failures are already surfaced through TranscriptionFailed.
        }

        _requestGate.Dispose();
    }

    /// <summary>
    /// Synchronous disposal for containers that tear down without an async path. In-flight requests are
    /// abandoned rather than blocked on, because the normal shutdown route already drains them in
    /// <see cref="StopSessionAsync"/>.
    /// </summary>
    public void Dispose()
    {
        if (MarkDisposed() is null)
        {
            return;
        }

        _requestGate.Dispose();
    }

    private Task? MarkDisposed()
    {
        lock (_bufferLock)
        {
            if (_disposed)
            {
                return null;
            }

            _disposed = true;
            _sessionActive = false;
            return _requestChain;
        }
    }

    private double BufferedSecondsUnlocked()
    {
        var bytesPerSecond = _audioOptions.TargetSampleRateHz *
            _audioOptions.TargetChannels *
            (_audioOptions.TargetBitsPerSample / 8);

        return bytesPerSecond <= 0 ? 0d : _pendingWindow.WrittenCount / (double)bytesPerSecond;
    }

    private byte[] TakeWindowUnlocked(out DateTimeOffset windowStartedAt)
    {
        windowStartedAt = _windowStartedAt ?? DateTimeOffset.UtcNow;
        var window = _pendingWindow.WrittenMemory.ToArray();
        _pendingWindow.Clear();
        _windowStartedAt = null;
        _windowHasAudibleContent = false;
        return window;
    }

    private void DiscardWindowUnlocked()
    {
        _pendingWindow.Clear();
        _windowStartedAt = null;
        _windowHasAudibleContent = false;
    }

    private void QueueTranscriptionRequest(byte[] pcmWindow, DateTimeOffset windowStartedAt)
    {
        // Chain requests so transcript order matches capture order, and so the audio queue keeps
        // draining while a request is in flight.
        lock (_bufferLock)
        {
            _requestChain = _requestChain.ContinueWith(
                _ => TranscribeWindowAsync(pcmWindow, windowStartedAt),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default).Unwrap();
        }
    }

    private async Task TranscribeWindowAsync(byte[] pcmWindow, DateTimeOffset windowStartedAt)
    {
        await _requestGate.WaitAsync(CancellationToken.None);

        try
        {
            var wav = PcmWavWriter.Wrap(
                pcmWindow,
                _audioOptions.TargetSampleRateHz,
                _audioOptions.TargetChannels,
                _audioOptions.TargetBitsPerSample);

            var attempts = Math.Max(1, _groqOptions.MaxRequestAttempts);
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    var text = await PostTranscriptionAsync(wav);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        FinalTranscriptReceived?.Invoke(new TranscriptionSegment(
                            text.Trim(),
                            IsFinal: true,
                            windowStartedAt,
                            DateTimeOffset.UtcNow,
                            Confidence: null));
                    }

                    return;
                }
                catch (GroqRequestException exception) when (exception.IsTransient && attempt < attempts)
                {
                    var delay = Math.Max(100, _groqOptions.RetryBaseDelayMilliseconds) * (int)Math.Pow(2, attempt - 1);
                    _logger.LogWarning(
                        "Groq transcription attempt {Attempt}/{Attempts} failed ({StatusCode}). Retrying in {DelayMs}ms.",
                        attempt,
                        attempts,
                        exception.StatusCode?.ToString() ?? "network",
                        delay);

                    await Task.Delay(delay);
                }
                catch (GroqRequestException exception)
                {
                    _logger.LogError(
                        "Groq transcription failed. StatusCode={StatusCode}, Transient={Transient}",
                        exception.StatusCode?.ToString() ?? "network",
                        exception.IsTransient);

                    EmitFailure(exception.UserMessage, exception.IsTransient, exception.StatusCode?.ToString());
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "An unexpected error occurred while transcribing a Groq audio window.");
            EmitFailure(
                "Groq transcription stopped unexpectedly. Some audio may not have been transcribed.",
                isRecoverable: false,
                providerStatusCode: null);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private async Task<string?> PostTranscriptionAsync(byte[] wav)
    {
        using var client = CreateClient();
        using var content = new MultipartFormDataContent();

        var fileContent = new ByteArrayContent(wav);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        content.Add(fileContent, "file", "window.wav");
        content.Add(new StringContent(_groqOptions.TranscriptionModel), "model");
        content.Add(new StringContent("json"), "response_format");
        content.Add(new StringContent("0"), "temperature");

        var language = NormalizeLanguage(_currentOptions?.Language);
        if (!string.IsNullOrWhiteSpace(language))
        {
            content.Add(new StringContent(language), "language");
        }

        HttpResponseMessage response;
        try
        {
            response = await client.PostAsync(_groqOptions.TranscriptionEndpoint, content);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new GroqRequestException(
                null,
                isTransient: true,
                "Groq could not be reached for transcription. Check the network connection.",
                exception);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                throw GroqRequestException.FromResponse(response.StatusCode, body, "transcription");
            }

            try
            {
                var payload = JsonSerializer.Deserialize<TranscriptionResponse>(body, JsonOptions);
                return payload?.Text;
            }
            catch (JsonException exception)
            {
                throw new GroqRequestException(
                    response.StatusCode,
                    isTransient: false,
                    "Groq returned an unreadable transcription response.",
                    exception);
            }
        }
    }

    private HttpClient CreateClient()
    {
        var client = _httpClientFactory.CreateClient(GroqOptions.HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(Math.Max(5, _groqOptions.RequestTimeoutSeconds));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _groqOptions.ApiKey);
        return client;
    }

    private static string? NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        // Groq expects an ISO-639-1 code such as "en", not a full culture name such as "en-US".
        var separatorIndex = language.IndexOf('-');
        return separatorIndex > 0 ? language[..separatorIndex] : language;
    }

    private void EmitFailure(string message, bool isRecoverable, string? providerStatusCode)
    {
        TranscriptionFailed?.Invoke(new TranscriptionError(message, isRecoverable, providerStatusCode));
    }

    private sealed class TranscriptionResponse
    {
        [JsonPropertyName("text")]
        public string? Text { get; init; }
    }
}

internal sealed class GroqRequestException : Exception
{
    public GroqRequestException(
        HttpStatusCode? statusCode,
        bool isTransient,
        string userMessage,
        Exception? innerException = null)
        : base(userMessage, innerException)
    {
        StatusCode = statusCode;
        IsTransient = isTransient;
        UserMessage = userMessage;
    }

    public HttpStatusCode? StatusCode { get; }

    public bool IsTransient { get; }

    public string UserMessage { get; }

    public static GroqRequestException FromResponse(HttpStatusCode statusCode, string body, string operation)
    {
        var transient = statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

        var message = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"Groq rejected the API key while performing {operation}. Verify SCREENSHAREPROTECTEDAPP_Groq__ApiKey.",
            HttpStatusCode.TooManyRequests =>
                $"Groq rate-limited the {operation} request. Some audio may not have been processed.",
            HttpStatusCode.NotFound =>
                $"The configured Groq model or endpoint was not found for {operation}. Check the configured model name.",
            HttpStatusCode.BadRequest =>
                $"Groq rejected the {operation} request as invalid. Check the configured model and audio format.",
            _ => $"Groq returned {(int)statusCode} while performing {operation}."
        };

        // Deliberately excludes the response body: it can echo request content.
        return new GroqRequestException(statusCode, transient, message);
    }
}
