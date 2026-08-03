namespace ScreenShareProtectedApp.Desktop.Configuration;

public sealed class GroqOptions
{
    public const string SectionName = "Groq";

    public const string HttpClientName = "GroqApi";

    public const string DefaultAnswerSystemPrompt =
        "You are a silent real-time screening assistant. The user is in a live call and reads your output off a " +
        "protected screen while speaking. You receive the interviewer's question plus recent call context. " +
        "Reply with three to five very short bullet points the user can read aloud naturally. Rules: start every " +
        "bullet with \"- \"; keep each bullet under fifteen words; no preamble, no sign-off, no headings, no " +
        "markdown emphasis; lead with the direct answer and follow with one concrete supporting detail; if the " +
        "question is ambiguous, answer the most likely reading instead of asking for clarification.";

    /// <summary>
    /// Never commit a value here. Supply it through the
    /// <c>SCREENSHAREPROTECTEDAPP_Groq__ApiKey</c> environment variable or an untracked local settings file.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";

    public string TranscriptionModel { get; set; } = "whisper-large-v3-turbo";

    public string AnswerModel { get; set; } = "llama-3.3-70b-versatile";

    public string AnswerSystemPrompt { get; set; } = DefaultAnswerSystemPrompt;

    public int MaxAnswerTokens { get; set; } = 400;

    public double AnswerTemperature { get; set; } = 0.3d;

    public int RequestTimeoutSeconds { get; set; } = 30;

    public int MaxRequestAttempts { get; set; } = 3;

    public int RetryBaseDelayMilliseconds { get; set; } = 400;

    /// <summary>
    /// Groq speech-to-text is a request/response endpoint rather than a socket, so audio is batched into
    /// windows of at least this length before a transcription request is issued.
    /// </summary>
    public double WhisperWindowSeconds { get; set; } = 4d;

    /// <summary>
    /// Hard ceiling for a single transcription window when no pause is detected.
    /// </summary>
    public double WhisperMaxWindowSeconds { get; set; } = 15d;

    public bool AutoAnswerEnabled { get; set; } = true;

    public int AnswerContextSegments { get; set; } = 6;

    /// <summary>
    /// When the API key is absent, fall back to the offline recognizer instead of failing the session.
    /// The active provider stays visible in the UI, and the fallback is logged as a warning.
    /// </summary>
    public bool FallbackToOfflineWhenApiKeyMissing { get; set; } = true;

    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);

    public string ResolvedBaseUrl => BaseUrl.TrimEnd('/');

    public string TranscriptionEndpoint => $"{ResolvedBaseUrl}/audio/transcriptions";

    public string ChatCompletionsEndpoint => $"{ResolvedBaseUrl}/chat/completions";
}
