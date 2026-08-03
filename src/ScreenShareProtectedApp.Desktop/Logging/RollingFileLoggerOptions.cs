using System.IO;

namespace ScreenShareProtectedApp.Desktop.Logging;

public sealed class RollingFileLoggerOptions
{
    public string DirectoryPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenShareProtectedApp",
        "Logs");

    public string FilePrefix { get; set; } = "screen-share-protected-app";

    public int RetentionDays { get; set; } = 14;
}
