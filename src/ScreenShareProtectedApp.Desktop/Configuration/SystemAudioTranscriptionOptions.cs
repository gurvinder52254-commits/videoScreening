namespace ScreenShareProtectedApp.Desktop.Configuration;

public sealed class SystemAudioTranscriptionOptions
{
    public const string SectionName = "SystemAudioTranscription";

    public string Provider { get; set; } = "Vosk";

    public string Language { get; set; } = "en-US";

    public string ModelPath { get; set; } = "assets/models/vosk-model-small-en-us-0.15";

    public int QueueCapacity { get; set; } = 24;

    public int TargetSampleRateHz { get; set; } = 16000;

    public short TargetChannels { get; set; } = 1;

    public short TargetBitsPerSample { get; set; } = 16;

    public int MaxReconnectAttempts { get; set; } = 3;

    public int ReconnectBaseDelayMilliseconds { get; set; } = 500;

    public int ReconnectMaxDelayMilliseconds { get; set; } = 5000;

    public int StopDrainTimeoutMilliseconds { get; set; } = 1500;

    public double SilenceThreshold { get; set; } = 0.015d;

    /// <summary>
    /// How many consecutive silent chunks are still forwarded to the recognizer before silence starts being
    /// dropped. Recognizers use a pause to close an utterance, so discarding every silent chunk prevents
    /// final transcript segments from ever being emitted mid-session. Forwarding a bounded run preserves that
    /// signal while keeping idle periods free.
    /// </summary>
    public int MaxTrailingSilenceChunks { get; set; } = 4;

    public int CaptureChunkAggregationMilliseconds { get; set; } = 250;

    public int TranscriptParagraphPauseThresholdSeconds { get; set; } = 10;
}
