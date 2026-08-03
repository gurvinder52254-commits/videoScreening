using System.Windows;
using Microsoft.Extensions.Logging;
using ScreenShareProtectedApp.Desktop.Security;
using ScreenShareProtectedApp.Desktop.ViewModels;

namespace ScreenShareProtectedApp.Desktop.Views;

public partial class ProtectedSecondaryWindow : CaptureProtectedWindow
{
    private readonly ProtectedSecondaryWindowViewModel _viewModel;

    public ProtectedSecondaryWindow(
        ProtectedSecondaryWindowViewModel viewModel,
        ICaptureProtectionService captureProtectionService,
        ILogger<ProtectedSecondaryWindow> logger)
        : base(captureProtectionService, logger)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = _viewModel;
    }

    protected override void OnProtectionChanged(CaptureProtectionResult result)
    {
        _viewModel.ApplyResult(result);
    }

    private async void RetryButton_OnClick(object sender, RoutedEventArgs e)
    {
        await EnableCaptureProtectionAsync();
    }
}
