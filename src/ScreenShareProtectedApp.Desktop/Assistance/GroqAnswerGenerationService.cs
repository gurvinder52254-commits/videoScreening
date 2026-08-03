using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Desktop.Assistance;

public sealed class GroqAnswerGenerationService : IAnswerGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GroqOptions _options;
    private readonly ILogger<GroqAnswerGenerationService> _logger;

    public GroqAnswerGenerationService(
        IHttpClientFactory httpClientFactory,
        IOptions<GroqOptions> options,
        ILogger<GroqAnswerGenerationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderDisplayName => "Groq";

    public string ModelName => _options.AnswerModel;

    public bool IsConfigured => _options.HasApiKey;

    public async Task<AnswerSuggestion> GenerateAsync(
        string question,
        IReadOnlyList<string> recentTranscriptContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            throw new ArgumentException("A question is required.", nameof(question));
        }

        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "The Groq API key is not configured. Set the SCREENSHAREPROTECTEDAPP_Groq__ApiKey environment " +
                "variable to enable answer generation.");
        }

        var requestedAt = DateTimeOffset.UtcNow;
        var attempts = Math.Max(1, _options.MaxRequestAttempts);

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var answer = await PostChatCompletionAsync(question, recentTranscriptContext, cancellationToken);
                var bullets = ExtractBullets(answer);

                return new AnswerSuggestion(
                    question,
                    answer,
                    bullets,
                    _options.AnswerModel,
                    requestedAt,
                    DateTimeOffset.UtcNow);
            }
            catch (GroqRequestException exception) when (exception.IsTransient && attempt < attempts)
            {
                var delay = Math.Max(100, _options.RetryBaseDelayMilliseconds) * (int)Math.Pow(2, attempt - 1);
                _logger.LogWarning(
                    "Groq answer attempt {Attempt}/{Attempts} failed ({StatusCode}). Retrying in {DelayMs}ms.",
                    attempt,
                    attempts,
                    exception.StatusCode?.ToString() ?? "network",
                    delay);

                await Task.Delay(delay, cancellationToken);
            }
            catch (GroqRequestException exception)
            {
                _logger.LogError(
                    "Groq answer generation failed. StatusCode={StatusCode}",
                    exception.StatusCode?.ToString() ?? "network");

                throw new InvalidOperationException(exception.UserMessage, exception);
            }
        }

        throw new InvalidOperationException("Groq answer generation did not complete after the configured retries.");
    }

    private async Task<string> PostChatCompletionAsync(
        string question,
        IReadOnlyList<string> recentTranscriptContext,
        CancellationToken cancellationToken)
    {
        var userContent = BuildUserContent(question, recentTranscriptContext);

        var payload = new ChatCompletionRequest
        {
            Model = _options.AnswerModel,
            Temperature = _options.AnswerTemperature,
            MaxTokens = Math.Max(64, _options.MaxAnswerTokens),
            Stream = false,
            Messages =
            [
                new ChatMessage { Role = "system", Content = _options.AnswerSystemPrompt },
                new ChatMessage { Role = "user", Content = userContent }
            ]
        };

        using var client = CreateClient();

        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(
                _options.ChatCompletionsEndpoint,
                payload,
                JsonOptions,
                cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException ||
            (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new GroqRequestException(
                null,
                isTransient: true,
                "Groq could not be reached for answer generation. Check the network connection.",
                exception);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw GroqRequestException.FromResponse(response.StatusCode, body, "answer generation");
            }

            ChatCompletionResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<ChatCompletionResponse>(body, JsonOptions);
            }
            catch (JsonException exception)
            {
                throw new GroqRequestException(
                    response.StatusCode,
                    isTransient: false,
                    "Groq returned an unreadable answer response.",
                    exception);
            }

            var content = parsed?.Choices?.FirstOrDefault()?.Message?.Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                throw new GroqRequestException(
                    response.StatusCode,
                    isTransient: true,
                    "Groq returned an empty answer.");
            }

            return content.Trim();
        }
    }

    private string BuildUserContent(string question, IReadOnlyList<string> recentTranscriptContext)
    {
        var builder = new StringBuilder();

        var contextCount = Math.Max(0, _options.AnswerContextSegments);
        if (contextCount > 0 && recentTranscriptContext.Count > 0)
        {
            builder.AppendLine("Recent call context (oldest first):");
            foreach (var line in recentTranscriptContext.TakeLast(contextCount))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    builder.AppendLine($"- {line.Trim()}");
                }
            }

            builder.AppendLine();
        }

        builder.AppendLine("Interviewer's question:");
        builder.Append(question.Trim());

        return builder.ToString();
    }

    private HttpClient CreateClient()
    {
        var client = _httpClientFactory.CreateClient(GroqOptions.HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(Math.Max(5, _options.RequestTimeoutSeconds));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        return client;
    }

    public static IReadOnlyList<string> ExtractBullets(string answer)
    {
        var bullets = new List<string>();

        foreach (var rawLine in answer.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) ||
                line.StartsWith("* ", StringComparison.Ordinal) ||
                line.StartsWith("• ", StringComparison.Ordinal))
            {
                bullets.Add(line[2..].Trim());
                continue;
            }

            if (line.Length > 2 && char.IsDigit(line[0]) && (line[1] == '.' || line[1] == ')'))
            {
                bullets.Add(line[2..].Trim());
                continue;
            }

            bullets.Add(line);
        }

        return bullets;
    }

    private sealed class ChatCompletionRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; init; } = string.Empty;

        [JsonPropertyName("messages")]
        public IReadOnlyList<ChatMessage> Messages { get; init; } = [];

        [JsonPropertyName("temperature")]
        public double Temperature { get; init; }

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; init; }

        [JsonPropertyName("stream")]
        public bool Stream { get; init; }
    }

    private sealed class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; init; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; init; } = string.Empty;
    }

    private sealed class ChatCompletionResponse
    {
        [JsonPropertyName("choices")]
        public IReadOnlyList<ChatChoice>? Choices { get; init; }
    }

    private sealed class ChatChoice
    {
        [JsonPropertyName("message")]
        public ChatMessage? Message { get; init; }
    }
}
