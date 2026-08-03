using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

public sealed class GroqWhisperRealtimeTranscriptionServiceTests
{
    private const int BytesPerSecond = 16000 * 2;    // 16 kHz, mono, 16-bit
    private const int QuarterSecondBytes = BytesPerSecond / 4;

    [Fact]
    public async Task AudioIsBatchedIntoOneRequestPerWindowAndCutAtAPause()
    {
        var handler = new RecordingHandler(Success("hello from groq"));
        await using var service = CreateService(handler, out _);

        var finals = new List<TranscriptionSegment>();
        service.FinalTranscriptReceived += finals.Add;

        await service.StartSessionAsync(DefaultOptions(), CancellationToken.None);

        // 4 s of speech reaches the 1 s minimum window; the trailing silent chunk closes it.
        for (var index = 0; index < 16; index++)
        {
            await service.SendAudioAsync(Speech(QuarterSecondBytes), CancellationToken.None);
        }

        Assert.Equal(0, handler.CallCount);   // no pause yet, ceiling not reached

        await service.SendAudioAsync(Silence(QuarterSecondBytes), CancellationToken.None);
        await service.StopSessionAsync(CancellationToken.None);

        Assert.Equal(1, handler.CallCount);
        Assert.Single(finals);
        Assert.Equal("hello from groq", finals[0].Text);
        Assert.True(finals[0].IsFinal);
    }

    [Fact]
    public async Task ContinuousSpeechIsFlushedAtTheHardCeiling()
    {
        var handler = new RecordingHandler(Success("first window"), Success("second window"));
        await using var service = CreateService(handler, out _, maxWindowSeconds: 2d);

        var finals = new List<TranscriptionSegment>();
        service.FinalTranscriptReceived += finals.Add;

        await service.StartSessionAsync(DefaultOptions(), CancellationToken.None);

        // 16 x 250 ms = 4 s of unbroken speech, which crosses the 2 s ceiling twice with no pause anywhere.
        for (var index = 0; index < 16; index++)
        {
            await service.SendAudioAsync(Speech(QuarterSecondBytes), CancellationToken.None);
        }

        await service.StopSessionAsync(CancellationToken.None);

        Assert.Equal(2, handler.CallCount);
        Assert.Equal(["first window", "second window"], finals.Select(segment => segment.Text));
    }

    [Fact]
    public async Task AWindowOfPureSilenceIsNeverSentToTheApi()
    {
        var handler = new RecordingHandler(Success("should not be used"));
        await using var service = CreateService(handler, out _);

        await service.StartSessionAsync(DefaultOptions(), CancellationToken.None);

        for (var index = 0; index < 40; index++)
        {
            await service.SendAudioAsync(Silence(QuarterSecondBytes), CancellationToken.None);
        }

        await service.StopSessionAsync(CancellationToken.None);

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TheRequestCarriesTheConfiguredModelAndAPlayableWavFile()
    {
        var handler = new RecordingHandler(Success("checked"));
        await using var service = CreateService(handler, out _);

        await service.StartSessionAsync(DefaultOptions(), CancellationToken.None);

        for (var index = 0; index < 8; index++)
        {
            await service.SendAudioAsync(Speech(QuarterSecondBytes), CancellationToken.None);
        }

        await service.SendAudioAsync(Silence(QuarterSecondBytes), CancellationToken.None);
        await service.StopSessionAsync(CancellationToken.None);

        Assert.Equal("https://groq.test/v1/audio/transcriptions", handler.LastRequestUri);
        Assert.Equal("test-key", handler.LastAuthorizationParameter);

        var body = handler.LastRequestBody ?? string.Empty;
        Assert.Contains("multipart/form-data", handler.LastContentType ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("test-whisper-model", body, StringComparison.Ordinal);
        Assert.Contains("window.wav", body, StringComparison.Ordinal);
        Assert.Contains("audio/wav", body, StringComparison.Ordinal);
        Assert.Contains("RIFF", body, StringComparison.Ordinal);
        Assert.Contains("WAVE", body, StringComparison.Ordinal);
        Assert.Contains("json", body, StringComparison.Ordinal);

        // Full culture names are narrowed to the ISO-639-1 code the API expects.
        Assert.Contains("language", body, StringComparison.Ordinal);
        Assert.DoesNotContain("en-US", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingApiKey_FailsTheSessionWithAnActionableMessage()
    {
        var handler = new RecordingHandler(Success("unused"));
        await using var service = CreateService(handler, out _, apiKey: string.Empty);

        TranscriptionError? reported = null;
        service.TranscriptionFailed += error => reported = error;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.StartSessionAsync(DefaultOptions(), CancellationToken.None));

        Assert.Equal(0, handler.CallCount);
        Assert.Contains("SCREENSHAREPROTECTEDAPP_Groq__ApiKey", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(reported);
        Assert.False(reported!.IsRecoverable);
    }

    [Fact]
    public async Task NonMonoInput_IsRejectedBeforeAnyRequest()
    {
        var handler = new RecordingHandler(Success("unused"));
        await using var service = CreateService(handler, out _);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.StartSessionAsync(
                new TranscriptionOptions("s", 16000, Channels: 2, BitsPerSample: 16, "d", "D", "en-US"),
                CancellationToken.None));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task AuthFailureIsReportedAsNonRecoverableWithoutRetrying()
    {
        var handler = new RecordingHandler((HttpStatusCode.Unauthorized, "{\"error\":\"bad key\"}"));
        await using var service = CreateService(handler, out _);

        TranscriptionError? reported = null;
        service.TranscriptionFailed += error => reported = error;

        await service.StartSessionAsync(DefaultOptions(), CancellationToken.None);

        for (var index = 0; index < 8; index++)
        {
            await service.SendAudioAsync(Speech(QuarterSecondBytes), CancellationToken.None);
        }

        await service.SendAudioAsync(Silence(QuarterSecondBytes), CancellationToken.None);
        await service.StopSessionAsync(CancellationToken.None);

        Assert.Equal(1, handler.CallCount);
        Assert.NotNull(reported);
        Assert.False(reported!.IsRecoverable);
        Assert.DoesNotContain("bad key", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendingAudioBeforeStart_Throws()
    {
        var handler = new RecordingHandler(Success("unused"));
        await using var service = CreateService(handler, out _);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendAudioAsync(Speech(QuarterSecondBytes), CancellationToken.None));
    }

    private static TranscriptionOptions DefaultOptions()
    {
        return new TranscriptionOptions(
            SessionId: Guid.NewGuid().ToString("D"),
            SampleRateHz: 16000,
            Channels: 1,
            BitsPerSample: 16,
            SelectedDeviceId: "device",
            SelectedDeviceName: "Speakers",
            Language: "en-US");
    }

    private static ReadOnlyMemory<byte> Speech(int byteCount)
    {
        // A loud square wave: well above the silence threshold.
        var buffer = new byte[byteCount];
        for (var offset = 0; offset + 1 < buffer.Length; offset += 2)
        {
            var value = (offset / 2 % 32) < 16 ? (short)12000 : (short)-12000;
            BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(offset, 2), value);
        }

        return buffer;
    }

    private static ReadOnlyMemory<byte> Silence(int byteCount)
    {
        return new byte[byteCount];
    }

    private static (HttpStatusCode, string) Success(string text)
    {
        return (HttpStatusCode.OK, JsonSerializer.Serialize(new { text }));
    }

    private static GroqWhisperRealtimeTranscriptionService CreateService(
        RecordingHandler handler,
        out GroqOptions options,
        string apiKey = "test-key",
        double windowSeconds = 1d,
        double maxWindowSeconds = 30d)
    {
        options = new GroqOptions
        {
            ApiKey = apiKey,
            BaseUrl = "https://groq.test/v1",
            TranscriptionModel = "test-whisper-model",
            WhisperWindowSeconds = windowSeconds,
            WhisperMaxWindowSeconds = maxWindowSeconds,
            MaxRequestAttempts = 3,
            RetryBaseDelayMilliseconds = 1
        };

        return new GroqWhisperRealtimeTranscriptionService(
            new StubHttpClientFactory(handler),
            Options.Create(options),
            Options.Create(new SystemAudioTranscriptionOptions
            {
                TargetSampleRateHz = 16000,
                TargetChannels = 1,
                TargetBitsPerSample = 16,
                SilenceThreshold = 0.015
            }),
            NullLogger<GroqWhisperRealtimeTranscriptionService>.Instance);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses;
        private int _callCount;

        public RecordingHandler(params (HttpStatusCode Status, string Body)[] responses)
        {
            _responses = new Queue<(HttpStatusCode, string)>(responses);
        }

        public int CallCount => Volatile.Read(ref _callCount);

        public string? LastRequestBody { get; private set; }

        public string? LastRequestUri { get; private set; }

        public string? LastAuthorizationParameter { get; private set; }

        public string? LastContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _callCount);
            LastRequestUri = request.RequestUri?.ToString();
            LastAuthorizationParameter = request.Headers.Authorization?.Parameter;

            if (request.Content is not null)
            {
                LastContentType = request.Content.Headers.ContentType?.ToString();
                var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                LastRequestBody = Encoding.Latin1.GetString(bytes);
            }

            (HttpStatusCode Status, string Body) response;
            lock (_responses)
            {
                response = _responses.Count > 0
                    ? _responses.Dequeue()
                    : (HttpStatusCode.OK, JsonSerializer.Serialize(new { text = string.Empty }));
            }

            return new HttpResponseMessage(response.Status)
            {
                Content = new StringContent(response.Body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public StubHttpClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name)
        {
            return new HttpClient(_handler, disposeHandler: false);
        }
    }
}
