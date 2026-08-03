using System.Text.RegularExpressions;

namespace ScreenShareProtectedApp.Desktop.Assistance;

public interface IQuestionDetector
{
    bool TryDetect(string? transcriptText, out string question);
}

/// <summary>
/// Heuristic question detector for live speech transcripts.
/// </summary>
/// <remarks>
/// Speech-to-text output is unreliable about punctuation, so a trailing question mark cannot be the only
/// signal. This detector also matches leading interrogatives and common interviewer phrasings, and it
/// evaluates the last sentence first because filler ("okay, great, so ...") usually precedes the question.
/// </remarks>
public sealed class QuestionDetector : IQuestionDetector
{
    private const int MinimumWordCount = 3;

    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);

    private static readonly string[] LeadingInterrogatives =
    [
        "what", "why", "how", "when", "where", "who", "whom", "whose", "which",
        "can you", "could you", "would you", "will you", "shall we",
        "do you", "did you", "does it", "have you", "has it", "had you",
        "are you", "is it", "is there", "was there", "were you", "am i",
        "tell me", "walk me", "explain", "describe", "give me", "share",
        "suppose", "imagine", "let us say", "lets say", "let's say"
    ];

    private static readonly string[] AnywhereMarkers =
    [
        "tell me about", "walk me through", "how would you", "how do you", "how did you",
        "what would you", "what do you", "what did you", "what is your", "what are your",
        "can you explain", "could you explain", "can you describe", "can you tell",
        "your experience with", "difference between", "why would you", "why did you",
        "any questions", "do you have any"
    ];

    public bool TryDetect(string? transcriptText, out string question)
    {
        question = string.Empty;

        var normalized = Normalize(transcriptText);
        if (normalized.Length == 0)
        {
            return false;
        }

        // Prefer the last sentence: interviewers commonly lead with filler.
        var sentences = SplitSentences(normalized);
        for (var index = sentences.Count - 1; index >= 0; index--)
        {
            var candidate = sentences[index];
            if (IsQuestion(candidate))
            {
                question = candidate;
                return true;
            }
        }

        if (IsQuestion(normalized))
        {
            question = normalized;
            return true;
        }

        return false;
    }

    private static bool IsQuestion(string candidate)
    {
        if (CountWords(candidate) < MinimumWordCount)
        {
            return false;
        }

        var lowered = candidate.ToLowerInvariant();

        if (lowered.EndsWith('?'))
        {
            return true;
        }

        var stripped = lowered.TrimStart('-', '–', ',', '.', ' ');

        // Drop leading discourse fillers so "so, tell me about x" still matches "tell me".
        foreach (var filler in new[] { "so ", "and ", "ok ", "okay ", "alright ", "right ", "now ", "well ", "um ", "uh " })
        {
            while (stripped.StartsWith(filler, StringComparison.Ordinal))
            {
                stripped = stripped[filler.Length..].TrimStart();
            }
        }

        foreach (var interrogative in LeadingInterrogatives)
        {
            if (stripped.StartsWith(interrogative + " ", StringComparison.Ordinal) ||
                string.Equals(stripped, interrogative, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (var marker in AnywhereMarkers)
        {
            if (lowered.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? string.Empty : WhitespaceRun.Replace(text, " ").Trim();
    }

    private static List<string> SplitSentences(string text)
    {
        var sentences = new List<string>();
        var start = 0;

        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not ('.' or '?' or '!'))
            {
                continue;
            }

            // Keep the terminator so the trailing '?' signal survives the split.
            var sentence = text[start..(index + 1)].Trim();
            if (sentence.Length > 0)
            {
                sentences.Add(sentence);
            }

            start = index + 1;
        }

        if (start < text.Length)
        {
            var tail = text[start..].Trim();
            if (tail.Length > 0)
            {
                sentences.Add(tail);
            }
        }

        return sentences;
    }

    private static int CountWords(string text)
    {
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    }
}
