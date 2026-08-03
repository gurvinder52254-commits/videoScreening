namespace ScreenShareProtectedApp.Desktop.Assistance;

public interface IAnswerGenerationService
{
    string ProviderDisplayName { get; }

    string ModelName { get; }

    bool IsConfigured { get; }

    Task<AnswerSuggestion> GenerateAsync(
        string question,
        IReadOnlyList<string> recentTranscriptContext,
        CancellationToken cancellationToken);
}
