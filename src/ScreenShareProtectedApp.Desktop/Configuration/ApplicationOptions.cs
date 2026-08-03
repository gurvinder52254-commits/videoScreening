namespace ScreenShareProtectedApp.Desktop.Configuration;

public sealed class ApplicationOptions
{
    public const string SectionName = "Application";

    public AppMode Mode { get; set; } = AppMode.Development;

    public bool EnableDynamicWatermark { get; set; } = true;

    public bool BlockClipboardCommands { get; set; } = true;

    public bool AllowProtectionDisable { get; set; } = true;

    public bool AllowUnprotectedTestWindow { get; set; } = true;

    public int WatermarkMoveIntervalSeconds { get; set; } = 4;
}
