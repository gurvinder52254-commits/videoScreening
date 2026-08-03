namespace ScreenShareProtectedApp.Desktop.Configuration;

public sealed class SessionContext
{
    public SessionContext()
    {
        CorrelationId = Guid.NewGuid().ToString("N");
        SessionIdentifier = CorrelationId[..8].ToUpperInvariant();
        DeviceName = Environment.MachineName;
        UserName = Environment.UserName;
        StartedAt = DateTimeOffset.UtcNow;
    }

    public string CorrelationId { get; }

    public string SessionIdentifier { get; }

    public string DeviceName { get; }

    public string UserName { get; }

    public DateTimeOffset StartedAt { get; }
}
