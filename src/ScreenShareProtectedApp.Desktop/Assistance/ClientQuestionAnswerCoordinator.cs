using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Desktop.Assistance;

public interface IClientQuestionAnswerCoordinator
{
    event Action<AnswerGenerationState, string?>? StateChanged;

    event Action<string>? QuestionDetected;

    event Action<AnswerSuggestion>? SuggestionReady;

    bool IsConfigured { get; }

    bool AutoAnswerEnabled { get; }

    string ProviderDisplayName { get; }

    string ModelName { get; }

    AnswerGenerationState State { get; }

    string? LastQuestion { get; }

    Task RegenerateAsync(CancellationToken cancellationToken);

    void Reset();
}

/// <summary>
/// Watches final transcript segments for interviewer questions and drives answer generation.
/// </summary>
public sealed class ClientQuestionAnswerCoordinator : IClientQuestionAnswerCoordinator, IDisposable
{
    private const int MaxContextSegments = 40;

    private readonly ISystemAudioTranscriptionService _transcriptionService;
    private readonly IAnswerGenerationService _answerGenerationService;
    private readonly IQuestionDetector _questionDetector;
    private readonly GroqOptions _options;
    private readonly ILogger<ClientQuestionAnswerCoordinator> _logger;

    private readonly object _stateLock = new();
    private readonly List<string> _recentContext = [];

    private CancellationTokenSource? _activeGeneration;
    private string? _activeSessionId;
    private string? _lastAnsweredQuestion;
    private bool _disposed;

    public ClientQuestionAnswerCoordinator(
        ISystemAudioTranscriptionService transcriptionService,
        IAnswerGenerationService answerGenerationService,
        IQuestionDetector questionDetector,
        IOptions<GroqOptions> options,
        ILogger<ClientQuestionAnswerCoordinator> logger)
    {
        _transcriptionService = transcriptionService;
        _answerGenerationService = answerGenerationService;
        _questionDetector = questionDetector;
        _options = options.Value;
        _logger = logger;

        _transcriptionService.FinalTranscriptReceived += OnFinalTranscriptReceived;
        _transcriptionService.StatusChanged += OnTranscriptionStatusChanged;
    }

    public event Action<AnswerGenerationState, string?>? StateChanged;

    public event Action<string>? QuestionDetected;

    public event Action<AnswerSuggestion>? SuggestionReady;

    public bool IsConfigured => _answerGenerationService.IsConfigured;

    public bool AutoAnswerEnabled => _options.AutoAnswerEnabled;

    public string ProviderDisplayName => _answerGenerationService.ProviderDisplayName;

    public string ModelName => _answerGenerationService.ModelName;

    public AnswerGenerationState State { get; private set; } = AnswerGenerationState.Idle;

    public string? LastQuestion { get; private set; }

    public Task RegenerateAsync(CancellationToken cancellationToken)
    {
        var question = LastQuestion;
        if (string.IsNullOrWhiteSpace(question))
        {
            return Task.CompletedTask;
        }

        // A manual regenerate must bypass the duplicate-question guard.
        lock (_stateLock)
        {
            _lastAnsweredQuestion = null;
        }

        return GenerateAsync(question, cancellationToken);
    }

    public void Reset()
    {
        lock (_stateLock)
        {
            _activeGeneration?.Cancel();
            _activeGeneration?.Dispose();
            _activeGeneration = null;
            _recentContext.Clear();
            _lastAnsweredQuestion = null;
        }

        LastQuestion = null;
        PublishState(AnswerGenerationState.Idle, null);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transcriptionService.FinalTranscriptReceived -= OnFinalTranscriptReceived;
        _transcriptionService.StatusChanged -= OnTranscriptionStatusChanged;

        lock (_stateLock)
        {
            _activeGeneration?.Cancel();
            _activeGeneration?.Dispose();
            _activeGeneration = null;
        }
    }

    private void OnTranscriptionStatusChanged(SystemAudioTranscriptionStatus status)
    {
        // A new capture session means the previous call's context no longer applies.
        if (status.SessionId is null || string.Equals(status.SessionId, _activeSessionId, StringComparison.Ordinal))
        {
            return;
        }

        _activeSessionId = status.SessionId;
        Reset();
    }

    private void OnFinalTranscriptReceived(TranscriptionSegment segment)
    {
        if (_disposed || string.IsNullOrWhiteSpace(segment.Text))
        {
            return;
        }

        lock (_stateLock)
        {
            _recentContext.Add(segment.Text.Trim());
            if (_recentContext.Count > MaxContextSegments)
            {
                _recentContext.RemoveRange(0, _recentContext.Count - MaxContextSegments);
            }
        }

        if (!_questionDetector.TryDetect(segment.Text, out var question))
        {
            return;
        }

        LastQuestion = question;
        QuestionDetected?.Invoke(question);

        if (!AutoAnswerEnabled)
        {
            return;
        }

        if (!IsConfigured)
        {
            PublishState(
                AnswerGenerationState.Error,
                "Answer generation is disabled because the Groq API key is not configured.");
            return;
        }

        lock (_stateLock)
        {
            if (IsDuplicateOfLastAnsweredQuestion(question))
            {
                return;
            }
        }

        _ = GenerateAsync(question, CancellationToken.None);
    }

    private bool IsDuplicateOfLastAnsweredQuestion(string question)
    {
        return _lastAnsweredQuestion is not null &&
            string.Equals(
                NormalizeForComparison(_lastAnsweredQuestion),
                NormalizeForComparison(question),
                StringComparison.OrdinalIgnoreCase);
    }

    private async Task GenerateAsync(string question, CancellationToken cancellationToken)
    {
        CancellationTokenSource generationSource;
        string[] context;

        lock (_stateLock)
        {
            // A newer question supersedes any in-flight request.
            _activeGeneration?.Cancel();
            _activeGeneration?.Dispose();
            generationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _activeGeneration = generationSource;
            _lastAnsweredQuestion = question;
            context = _recentContext.ToArray();
        }

        PublishState(AnswerGenerationState.Generating, null);

        try
        {
            var suggestion = await _answerGenerationService.GenerateAsync(
                question,
                context,
                generationSource.Token);

            if (generationSource.IsCancellationRequested)
            {
                return;
            }

            SuggestionReady?.Invoke(suggestion);
            PublishState(AnswerGenerationState.Ready, null);

            _logger.LogInformation(
                "Generated a client-question answer. Model={Model}, LatencyMs={LatencyMs}, BulletCount={BulletCount}",
                suggestion.Model,
                (int)suggestion.Latency.TotalMilliseconds,
                suggestion.Bullets.Count);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer question or cancelled on shutdown.
        }
        catch (Exception exception)
        {
            // Deliberately logs no transcript or question text.
            _logger.LogError(exception, "Generating a client-question answer failed.");

            lock (_stateLock)
            {
                _lastAnsweredQuestion = null;
            }

            PublishState(
                AnswerGenerationState.Error,
                exception is InvalidOperationException
                    ? exception.Message
                    : "The answer could not be generated. Review the local logs for non-sensitive diagnostics.");
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeGeneration, generationSource))
                {
                    _activeGeneration = null;
                }
            }

            generationSource.Dispose();
        }
    }

    private void PublishState(AnswerGenerationState state, string? errorMessage)
    {
        State = state;
        StateChanged?.Invoke(state, errorMessage);
    }

    private static string NormalizeForComparison(string text)
    {
        return new string(text.Where(character => char.IsLetterOrDigit(character) || character == ' ')
            .ToArray()).Trim();
    }
}
