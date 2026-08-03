using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Assistance;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

public sealed class GroqAnswerGenerationServiceTests
{
    [Fact]
    public async Task GenerateAsync_SendsTheConfiguredModelPromptAndContext()
    {
        var handler = new RecordingHandler(SuccessBody("- First point\n- Second point"));
        var service = CreateService(handler, out _);

        var suggestion = await service.GenerateAsync(
            "What is your experience with Azure?",
            ["earlier line one", "earlier line two"],
            CancellationToken.None);

        Assert.NotNull(handler.LastRequestBody);
        using var document = JsonDocument.Parse(handler.LastRequestBody!);
        var root = document.RootElement;

        Assert.Equal("test-answer-model", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(256, root.GetProperty("max_tokens").GetInt32());

        var messages = root.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());

        var userContent = messages[1].GetProperty("content").GetString() ?? string.Empty;
        Assert.Contains("What is your experience with Azure?", userContent, StringComparison.Ordinal);
        Assert.Contains("earlier line two", userContent, StringComparison.Ordinal);

        Assert.Equal("https://groq.test/v1/chat/completions", handler.LastRequestUri);
        Assert.Equal("Bearer", handler.LastAuthorizationScheme);
        Assert.Equal("test-key", handler.LastAuthorizationParameter);

        Assert.Equal(["First point", "Second point"], suggestion.Bullets);
        Assert.Equal("test-answer-model", suggestion.Model);
    }

    [Fact]
    public async Task GenerateAsync_RetriesTransientFailuresThenSucceeds()
    {
        var handler = new RecordingHandler(
            (HttpStatusCode.ServiceUnavailable, "{}"),
            SuccessBody("- Recovered"));
        var service = CreateService(handler, out _);

        var suggestion = await service.GenerateAsync("How do you test this?", [], CancellationToken.None);

        Assert.Equal(2, handler.CallCount);
        Assert.Equal(["Recovered"], suggestion.Bullets);
    }

    [Fact]
    public async Task GenerateAsync_DoesNotRetryAuthFailuresAndKeepsTheBodyOutOfTheMessage()
    {
        var handler = new RecordingHandler(
            (HttpStatusCode.Unauthorized, "{\"error\":{\"message\":\"secret-echo-of-request\"}}"));
        var service = CreateService(handler, out _);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateAsync("What is your notice period?", [], CancellationToken.None));

        Assert.Equal(1, handler.CallCount);
        Assert.Contains("API key", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-echo-of-request", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateAsync_WithoutApiKey_FailsBeforeAnyNetworkCall()
    {
        var handler = new RecordingHandler(SuccessBody("- unused"));
        var service = CreateService(handler, out _, apiKey: string.Empty);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateAsync("What is your name?", [], CancellationToken.None));

        Assert.Equal(0, handler.CallCount);
        Assert.Contains("SCREENSHAREPROTECTEDAPP_Groq__ApiKey", exception.Message, StringComparison.Ordinal);
        Assert.False(service.IsConfigured);
    }

    [Theory]
    [InlineData("- alpha\n- beta", new[] { "alpha", "beta" })]
    [InlineData("* alpha\n* beta", new[] { "alpha", "beta" })]
    [InlineData("1. alpha\n2. beta", new[] { "alpha", "beta" })]
    [InlineData("alpha\nbeta", new[] { "alpha", "beta" })]
    public void ExtractBullets_NormalizesTheCommonBulletShapes(string answer, string[] expected)
    {
        Assert.Equal(expected, GroqAnswerGenerationService.ExtractBullets(answer));
    }

    private static (HttpStatusCode, string) SuccessBody(string content)
    {
        var payload = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { role = "assistant", content } } }
        });

        return (HttpStatusCode.OK, payload);
    }

    private static GroqAnswerGenerationService CreateService(
        RecordingHandler handler,
        out GroqOptions options,
        string apiKey = "test-key")
    {
        options = new GroqOptions
        {
            ApiKey = apiKey,
            BaseUrl = "https://groq.test/v1",
            AnswerModel = "test-answer-model",
            MaxAnswerTokens = 256,
            MaxRequestAttempts = 3,
            RetryBaseDelayMilliseconds = 1,
            AnswerContextSegments = 6
        };

        return new GroqAnswerGenerationService(
            new StubHttpClientFactory(handler),
            Options.Create(options),
            NullLogger<GroqAnswerGenerationService>.Instance);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses;

        public RecordingHandler(params (HttpStatusCode Status, string Body)[] responses)
        {
            _responses = new Queue<(HttpStatusCode, string)>(responses);
        }

        public int CallCount { get; private set; }

        public string? LastRequestBody { get; private set; }

        public string? LastRequestUri { get; private set; }

        public string? LastAuthorizationScheme { get; private set; }

        public string? LastAuthorizationParameter { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequestUri = request.RequestUri?.ToString();
            LastAuthorizationScheme = request.Headers.Authorization?.Scheme;
            LastAuthorizationParameter = request.Headers.Authorization?.Parameter;

            if (request.Content is not null)
            {
                LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            var (status, body) = _responses.Count > 0
                ? _responses.Dequeue()
                : (HttpStatusCode.InternalServerError, "{}");

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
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
