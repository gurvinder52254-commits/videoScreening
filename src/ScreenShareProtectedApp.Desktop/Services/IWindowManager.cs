using System.Windows;

namespace ScreenShareProtectedApp.Desktop.Services;

public interface IWindowManager
{
    void ShowProtectedSecondaryWindow(Window? owner);

    void ShowUnprotectedTestWindow(Window? owner);
}
