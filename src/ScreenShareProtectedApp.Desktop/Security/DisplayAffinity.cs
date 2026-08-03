namespace ScreenShareProtectedApp.Desktop.Security;

public enum DisplayAffinity : uint
{
    None = 0x00000000,
    Monitor = 0x00000001,
    ExcludeFromCapture = 0x00000011
}
