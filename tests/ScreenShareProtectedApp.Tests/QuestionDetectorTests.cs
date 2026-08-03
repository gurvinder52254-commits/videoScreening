using ScreenShareProtectedApp.Desktop.Assistance;

namespace ScreenShareProtectedApp.Tests;

public sealed class QuestionDetectorTests
{
    private readonly QuestionDetector _detector = new();

    [Theory]
    [InlineData("What is your experience with Azure?")]
    [InlineData("how would you scale this service")]                 // no punctuation from speech-to-text
    [InlineData("Tell me about a time you handled a production outage")]
    [InlineData("can you walk me through your deployment process")]
    [InlineData("So, why did you leave your last role")]             // leading filler
    [InlineData("okay great so what do you know about our product")] // stacked filler
    [InlineData("Describe the difference between a thread and a task")]
    [InlineData("Do you have any questions for us?")]
    public void TryDetect_RecognizesInterviewerQuestions(string transcript)
    {
        Assert.True(_detector.TryDetect(transcript, out var question));
        Assert.False(string.IsNullOrWhiteSpace(question));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("yeah")]
    [InlineData("okay sounds good")]
    [InlineData("I worked at a startup for three years building payment systems")]
    [InlineData("thanks for joining the call today")]
    public void TryDetect_IgnoresStatementsAndNoise(string? transcript)
    {
        Assert.False(_detector.TryDetect(transcript, out var question));
        Assert.Equal(string.Empty, question);
    }

    [Fact]
    public void TryDetect_PrefersTheTrailingQuestionOverEarlierFiller()
    {
        var transcript = "Okay that makes sense. Thanks for sharing. How do you handle database migrations?";

        Assert.True(_detector.TryDetect(transcript, out var question));

        Assert.Equal("How do you handle database migrations?", question);
    }

    [Fact]
    public void TryDetect_PicksTheLastQuestionWhenTwoAreAsked()
    {
        var transcript = "What is your notice period? Also when could you start?";

        Assert.True(_detector.TryDetect(transcript, out var question));

        Assert.Equal("Also when could you start?", question);
    }

    [Fact]
    public void TryDetect_CollapsesWhitespaceFromTranscriptJoins()
    {
        Assert.True(_detector.TryDetect("  what   is    your   greatest strength  ", out var question));

        Assert.Equal("what is your greatest strength", question);
    }
}
