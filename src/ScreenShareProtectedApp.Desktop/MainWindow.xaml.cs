using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Configuration;
using ScreenShareProtectedApp.Desktop.Security;
using ScreenShareProtectedApp.Desktop.Services;
using ScreenShareProtectedApp.Desktop.ViewModels;

namespace ScreenShareProtectedApp.Desktop;

public partial class MainWindow : CaptureProtectedWindow
{
    private readonly MainViewModel _viewModel;
    private readonly IWindowManager _windowManager;
    private readonly ILogger<MainWindow> _logger;
    private readonly ApplicationOptions _options;
    private readonly DispatcherTimer _runtimeTimer;

    private int _tickCount;
    private int _watermarkIndex;
    private bool _hasInitializedSystemAudio;

    public MainWindow(
        MainViewModel viewModel,
        ICaptureProtectionService captureProtectionService,
        IWindowManager windowManager,
        ILogger<MainWindow> logger,
        IOptions<ApplicationOptions> options)
        : base(captureProtectionService, logger)
    {
        _viewModel = viewModel;
        _windowManager = windowManager;
        _logger = logger;
        _options = options.Value;

        InitializeComponent();
        DataContext = _viewModel;
        Loaded += OnLoaded;

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, OnClipboardCommandExecuted, OnClipboardCommandCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Cut, OnClipboardCommandExecuted, OnClipboardCommandCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, OnClipboardCommandExecuted, OnClipboardCommandCanExecute));

        _runtimeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _runtimeTimer.Tick += OnRuntimeTimerTick;
        _runtimeTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _runtimeTimer.Stop();
        _runtimeTimer.Tick -= OnRuntimeTimerTick;

        base.OnClosed(e);
    }

    protected override void OnProtectionChanged(CaptureProtectionResult result)
    {
        _viewModel.ApplyProtectionResult(result);
    }

    private async void EnableProtectionButton_OnClick(object sender, RoutedEventArgs e)
    {
        await RunProtectionActionAsync(EnableCaptureProtectionAsync, "Re-applying WDA_EXCLUDEFROMCAPTURE.");
    }

    private async void DisableProtectionButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_options.AllowProtectionDisable || !_viewModel.IsDevelopmentMode)
        {
            return;
        }

        await RunProtectionActionAsync(DisableCaptureProtectionAsync, "Removing display-affinity protection for development testing.");
    }

    private void RecheckStatusButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SetLoadingState("Reading the currently applied display affinity.");
        RefreshCaptureProtectionStatus();
    }

    private async void RetryProtectionButton_OnClick(object sender, RoutedEventArgs e)
    {
        await RunProtectionActionAsync(EnableCaptureProtectionAsync, "Retrying capture protection after a fail-closed result.");
    }

    private void OpenProtectedSecondaryWindowButton_OnClick(object sender, RoutedEventArgs e)
    {
        _windowManager.ShowProtectedSecondaryWindow(this);
    }

    private void OpenUnprotectedTestWindowButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CanOpenUnprotectedTestWindow)
        {
            _windowManager.ShowUnprotectedTestWindow(this);
        }
    }

    private async void RefreshOutputDevicesButton_OnClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.RefreshOutputDevicesAsync(CancellationToken.None);
    }

    private async void StartSystemAudioTranscriptionButton_OnClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.StartSystemAudioTranscriptionAsync(CancellationToken.None);
    }

    private async void StopSystemAudioTranscriptionButton_OnClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.StopSystemAudioTranscriptionAsync(CancellationToken.None);
    }

    private void ClearTranscriptButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearTranscript();
    }

    private async void RegenerateAnswerButton_OnClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.RegenerateAnswerAsync(CancellationToken.None);
    }

    private void ClearAnswersButton_OnClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearAnswers();
    }

    private async Task RunProtectionActionAsync(
        Func<Task<CaptureProtectionResult>> action,
        string loadingMessage)
    {
        _viewModel.SetLoadingState(loadingMessage);
        await action();
    }

    private void OnRuntimeTimerTick(object? sender, EventArgs e)
    {
        _tickCount++;
        if (_options.EnableDynamicWatermark && _options.WatermarkMoveIntervalSeconds > 0 && _tickCount % _options.WatermarkMoveIntervalSeconds == 0)
        {
            _watermarkIndex++;
        }

        _viewModel.UpdateRuntimeState(DateTimeOffset.Now, _tickCount, _watermarkIndex);
    }

    private void OnClipboardCommandCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_viewModel.ShouldBlockClipboard;
        e.Handled = _viewModel.ShouldBlockClipboard;
    }

    private void OnClipboardCommandExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (_viewModel.ShouldBlockClipboard)
        {
            _logger.LogInformation("Blocked a clipboard command while protected content was active.");
            e.Handled = true;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hasInitializedSystemAudio)
        {
            return;
        }

        _hasInitializedSystemAudio = true;
        await _viewModel.InitializeSystemAudioAsync(CancellationToken.None);
    }
}
