using System.Windows.Media;
using ScreenShareProtectedApp.Desktop.Security;

namespace ScreenShareProtectedApp.Desktop.ViewModels;

public sealed class ProtectedSecondaryWindowViewModel : ViewModelBase
{
    private string _status = "Waiting for protection";
    private string _detail = "Sensitive preview content remains hidden until the secondary window verifies capture protection.";
    private string _timestamp = DateTimeOffset.Now.ToString("F");
    private string _currentAffinity = DisplayAffinity.None.ToString();
    private bool _isLoadingVisible = true;
    private bool _isProtectedContentVisible;
    private bool _isErrorVisible;
    private Brush _statusBrush = Brushes.Goldenrod;

    public string WindowTitle => "Protected Secondary Window";

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value);
    }

    public string Timestamp
    {
        get => _timestamp;
        private set => SetProperty(ref _timestamp, value);
    }

    public string CurrentAffinity
    {
        get => _currentAffinity;
        private set => SetProperty(ref _currentAffinity, value);
    }

    public bool IsLoadingVisible
    {
        get => _isLoadingVisible;
        private set => SetProperty(ref _isLoadingVisible, value);
    }

    public bool IsProtectedContentVisible
    {
        get => _isProtectedContentVisible;
        private set => SetProperty(ref _isProtectedContentVisible, value);
    }

    public bool IsErrorVisible
    {
        get => _isErrorVisible;
        private set => SetProperty(ref _isErrorVisible, value);
    }

    public Brush StatusBrush
    {
        get => _statusBrush;
        private set => SetProperty(ref _statusBrush, value);
    }

    public void ApplyResult(CaptureProtectionResult result)
    {
        CurrentAffinity = result.AppliedAffinity.ToString();
        Timestamp = DateTimeOffset.Now.ToString("F");

        if (result.Success)
        {
            IsLoadingVisible = false;
            IsProtectedContentVisible = true;
            IsErrorVisible = false;
            Status = "Protected";
            Detail = "This secondary top-level window verified WDA_EXCLUDEFROMCAPTURE independently.";
            StatusBrush = Brushes.SeaGreen;
            return;
        }

        IsLoadingVisible = false;
        IsProtectedContentVisible = false;
        IsErrorVisible = true;
        Status = "Blocked";
        Detail = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? "The secondary window failed closed."
            : result.ErrorMessage;
        StatusBrush = Brushes.Firebrick;
    }
}
