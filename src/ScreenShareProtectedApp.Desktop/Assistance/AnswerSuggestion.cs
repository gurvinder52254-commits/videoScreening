namespace ScreenShareProtectedApp.Desktop.Assistance;

public enum AnswerGenerationState
{
    Idle,
    Generating,
    Ready,
    Error
}

public sealed record AnswerSuggestion(
    string Question,
    string Answer,
    IReadOnlyList<string> Bullets,
    string Model,
    DateTimeOffset RequestedAt,
    DateTimeOffset CompletedAt)
{
    public TimeSpan Latency => CompletedAt - RequestedAt;

    public string LatencyText => $"{Latency.TotalSeconds:F1}s";
}
