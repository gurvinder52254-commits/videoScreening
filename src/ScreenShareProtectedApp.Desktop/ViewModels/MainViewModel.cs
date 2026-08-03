using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Assistance;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;
using ScreenShareProtectedApp.Desktop.Security;
using ScreenShareProtectedApp.Desktop.Services;

namespace ScreenShareProtectedApp.Desktop.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private const string DefaultElapsedSessionTime = "00:00:00";

    private readonly ApplicationOptions _options;
    private readonly TimeSpan _transcriptParagraphPauseThreshold;
    private readonly SessionContext _sessionContext;
    private readonly IAudioDeviceService _audioDeviceService;
    private readonly ISystemAudioTranscriptionService _systemAudioTranscriptionService;
    private readonly IClientQuestionAnswerCoordinator _answerCoordinator;
    private readonly ILogger<MainViewModel> _logger;

    private string _protectionStatus = "Initializing capture protection";
    private string _protectionDetail = "The window is still neutral while protection is being applied.";
    private string _operatingSystemVersion = string.Empty;
    private string _operatingSystemSupport = string.Empty;
    private string _currentAffinity = DisplayAffinity.None.ToString();
    private string _windowHandle = "Not available";
    private string _nativeError = "None";
    private string _currentTimestamp = DateTimeOffset.Now.ToString("F");
    private int _animatedCounter;
    private bool _isLoadingVisible = true;
    private bool _isProtectedContentVisible;
    private bool _isErrorVisible;
    private string _watermarkText = string.Empty;
    private Thickness _watermarkMargin = new(24);
    private Brush _statusBrush = Brushes.Goldenrod;
    private AudioOutputDevice? _selectedOutputDevice;
    private string _systemAudioCaptureStatus;
    private string _systemAudioConnectionStatus;
    private string _systemAudioErrorMessage = string.Empty;
    private string _currentPartialTranscript = string.Empty;
    private string _elapsedSessionTime = DefaultElapsedSessionTime;
    private string _activeOutputDeviceName = "No active output device selected.";
    private string _sourceAudioFormat = "Pending";
    private string _normalizedAudioFormat;
    private string _listeningIndicatorText = "Not listening";
    private bool _isSystemAudioBusy;
    private bool _isListeningIndicatorVisible;
    private bool _hasAcknowledgedSystemAudioConsent;
    private DateTimeOffset? _systemAudioSessionStartedAt;
    private bool _hasInitializedSystemAudio;
    private string _detectedClientQuestion = string.Empty;
    private string _answerStatusText = "Waiting for a client question.";
    private string _answerErrorMessage = string.Empty;
    private string _answerLatencyText = string.Empty;
    private bool _isAnswerGenerating;
    private AnswerSuggestion? _currentAnswer;

    public MainViewModel(
        OperatingSystemService operatingSystemService,
        IOptions<ApplicationOptions> options,
        IOptions<SystemAudioTranscriptionOptions> transcriptionOptions,
        SessionContext sessionContext,
        IAudioDeviceService audioDeviceService,
        ISystemAudioTranscriptionService systemAudioTranscriptionService,
        IClientQuestionAnswerCoordinator answerCoordinator,
        ILogger<MainViewModel> logger)
    {
        _options = options.Value;
        _transcriptParagraphPauseThreshold = TimeSpan.FromSeconds(Math.Max(1, transcriptionOptions.Value.TranscriptParagraphPauseThresholdSeconds));
        _sessionContext = sessionContext;
        _audioDeviceService = audioDeviceService;
        _systemAudioTranscriptionService = systemAudioTranscriptionService;
        _answerCoordinator = answerCoordinator;
        _logger = logger;

        var osInfo = operatingSystemService.GetCurrentInfo();
        _operatingSystemVersion = osInfo.DisplayVersion;
        _operatingSystemSupport = operatingSystemService.GetSupportMessage();
        _watermarkText = BuildWatermark(DateTimeOffset.Now);

        var currentStatus = _systemAudioTranscriptionService.CurrentStatus;
        _systemAudioCaptureStatus = currentStatus.CaptureStatusText;
        _systemAudioConnectionStatus = currentStatus.ConnectionStatusText;
        _normalizedAudioFormat = currentStatus.NormalizedFormatDescription ?? "16 kHz, PCM 16-bit, mono";

        ApplicationTitle = "ScreenShareProtectedApp";
        ModeText = _options.Mode.ToString();
        IsDevelopmentMode = _options.Mode == AppMode.Development;
        CanDisableProtection = IsDevelopmentMode && _options.AllowProtectionDisable;
        CanOpenUnprotectedTestWindow = IsDevelopmentMode && _options.AllowUnprotectedTestWindow;
        SessionIdentifier = _sessionContext.SessionIdentifier;
        LimitationNotice = "Confirmed Windows behavior applies only to supported APIs that respect display-affinity protection. This is not DRM and it is not bypass-proof.";
        SystemAudioNotice = "System audio transcription captures audio playing through the selected Windows output device. Other application sounds may also be transcribed.";
        SystemAudioConsentNotice = "This feature captures audio playing through your selected Windows output device. It may capture calls, music, videos, notifications, and other application sounds. Ensure you have permission before transcribing other people.";
        TranscriptionProviderName = currentStatus.ProviderDisplayName;
        OutputDevices = new ObservableCollection<AudioOutputDevice>();
        FinalTranscriptSegments = new ObservableCollection<TranscriptionSegment>();
        AnswerHistory = new ObservableCollection<AnswerSuggestion>();

        AnswerProviderName = _answerCoordinator.ProviderDisplayName;
        AnswerModelName = _answerCoordinator.ModelName;
        IsAnswerAssistConfigured = _answerCoordinator.IsConfigured;
        AnswerAssistNotice =
            "Detected interviewer questions are sent to the configured answer provider. Suggested answers stay " +
            "inside this capture-protected window and are never written to disk.";

        if (!IsAnswerAssistConfigured)
        {
            _answerStatusText = "Answer generation is off: no Groq API key is configured.";
        }

        _systemAudioTranscriptionService.StatusChanged += OnSystemAudioStatusChanged;
        _systemAudioTranscriptionService.PartialTranscriptReceived += OnPartialTranscriptReceived;
        _systemAudioTranscriptionService.FinalTranscriptReceived += OnFinalTranscriptReceived;

        _answerCoordinator.QuestionDetected += OnClientQuestionDetected;
        _answerCoordinator.SuggestionReady += OnAnswerSuggestionReady;
        _answerCoordinator.StateChanged += OnAnswerStateChanged;
    }

    public string ApplicationTitle { get; }

    public string ModeText { get; }

    public bool IsDevelopmentMode { get; }

    public bool CanDisableProtection { get; }

    public bool CanOpenUnprotectedTestWindow { get; }

    public string SessionIdentifier { get; }

    public string LimitationNotice { get; }

    public string SystemAudioNotice { get; }

    public string SystemAudioConsentNotice { get; }

    public string TranscriptionProviderName { get; }

    public ObservableCollection<AudioOutputDevice> OutputDevices { get; }

    public ObservableCollection<TranscriptionSegment> FinalTranscriptSegments { get; }

    public ObservableCollection<AnswerSuggestion> AnswerHistory { get; }

    public string AnswerProviderName { get; }

    public string AnswerModelName { get; }

    public bool IsAnswerAssistConfigured { get; }

    public string AnswerAssistNotice { get; }

    public string DetectedClientQuestion
    {
        get => _detectedClientQuestion;
        private set
        {
            if (SetProperty(ref _detectedClientQuestion, value))
            {
                RaisePropertyChanged(nameof(HasDetectedClientQuestion));
                RaisePropertyChanged(nameof(CanRegenerateAnswer));
            }
        }
    }

    public bool HasDetectedClientQuestion => !string.IsNullOrWhiteSpace(DetectedClientQuestion);

    public string AnswerStatusText
    {
        get => _answerStatusText;
        private set => SetProperty(ref _answerStatusText, value);
    }

    public string AnswerErrorMessage
    {
        get => _answerErrorMessage;
        private set
        {
            if (SetProperty(ref _answerErrorMessage, value))
            {
                RaisePropertyChanged(nameof(IsAnswerErrorVisible));
            }
        }
    }

    public bool IsAnswerErrorVisible => !string.IsNullOrWhiteSpace(AnswerErrorMessage);

    public string AnswerLatencyText
    {
        get => _answerLatencyText;
        private set
        {
            if (SetProperty(ref _answerLatencyText, value))
            {
                RaisePropertyChanged(nameof(HasAnswerLatency));
            }
        }
    }

    public bool HasAnswerLatency => !string.IsNullOrWhiteSpace(AnswerLatencyText);

    public bool IsAnswerGenerating
    {
        get => _isAnswerGenerating;
        private set
        {
            if (SetProperty(ref _isAnswerGenerating, value))
            {
                RaisePropertyChanged(nameof(CanRegenerateAnswer));
            }
        }
    }

    public AnswerSuggestion? CurrentAnswer
    {
        get => _currentAnswer;
        private set
        {
            if (SetProperty(ref _currentAnswer, value))
            {
                RaisePropertyChanged(nameof(CurrentAnswerBullets));
                RaisePropertyChanged(nameof(HasCurrentAnswer));
            }
        }
    }

    public IReadOnlyList<string> CurrentAnswerBullets => CurrentAnswer?.Bullets ?? Array.Empty<string>();

    public bool HasCurrentAnswer => CurrentAnswer is not null;

    public bool HasAnswerHistory => AnswerHistory.Count > 0;

    public bool CanRegenerateAnswer =>
        IsAnswerAssistConfigured && HasDetectedClientQuestion && !IsAnswerGenerating;

    public string ProtectionStatus
    {
        get => _protectionStatus;
        private set => SetProperty(ref _protectionStatus, value);
    }

    public string ProtectionDetail
    {
        get => _protectionDetail;
        private set => SetProperty(ref _protectionDetail, value);
    }

    public Brush StatusBrush
    {
        get => _statusBrush;
        private set => SetProperty(ref _statusBrush, value);
    }

    public string OperatingSystemVersion
    {
        get => _operatingSystemVersion;
        private set => SetProperty(ref _operatingSystemVersion, value);
    }

    public string OperatingSystemSupport
    {
        get => _operatingSystemSupport;
        private set => SetProperty(ref _operatingSystemSupport, value);
    }

    public string CurrentAffinity
    {
        get => _currentAffinity;
        private set => SetProperty(ref _currentAffinity, value);
    }

    public string WindowHandle
    {
        get => _windowHandle;
        private set => SetProperty(ref _windowHandle, value);
    }

    public string NativeError
    {
        get => _nativeError;
        private set => SetProperty(ref _nativeError, value);
    }

    public string CurrentTimestamp
    {
        get => _currentTimestamp;
        private set => SetProperty(ref _currentTimestamp, value);
    }

    public int AnimatedCounter
    {
        get => _animatedCounter;
        private set => SetProperty(ref _animatedCounter, value);
    }

    public bool IsLoadingVisible
    {
        get => _isLoadingVisible;
        private set => SetProperty(ref _isLoadingVisible, value);
    }

    public bool IsProtectedContentVisible
    {
        get => _isProtectedContentVisible;
        private set
        {
            if (SetProperty(ref _isProtectedContentVisible, value))
            {
                RaiseAudioCommandStateChanged();
            }
        }
    }

    public bool IsErrorVisible
    {
        get => _isErrorVisible;
        private set => SetProperty(ref _isErrorVisible, value);
    }

    public string WatermarkText
    {
        get => _watermarkText;
        private set => SetProperty(ref _watermarkText, value);
    }

    public Thickness WatermarkMargin
    {
        get => _watermarkMargin;
        private set => SetProperty(ref _watermarkMargin, value);
    }

    public bool ShouldBlockClipboard => _options.BlockClipboardCommands && IsProtectedContentVisible;

    public AudioOutputDevice? SelectedOutputDevice
    {
        get => _selectedOutputDevice;
        set
        {
            if (SetProperty(ref _selectedOutputDevice, value))
            {
                ActiveOutputDeviceName = value?.FriendlyName ?? "No active output device selected.";
                RaiseAudioCommandStateChanged();
            }
        }
    }

    public string SystemAudioCaptureStatus
    {
        get => _systemAudioCaptureStatus;
        private set => SetProperty(ref _systemAudioCaptureStatus, value);
    }

    public string SystemAudioConnectionStatus
    {
        get => _systemAudioConnectionStatus;
        private set => SetProperty(ref _systemAudioConnectionStatus, value);
    }

    public string SystemAudioErrorMessage
    {
        get => _systemAudioErrorMessage;
        private set
        {
            if (SetProperty(ref _systemAudioErrorMessage, value))
            {
                RaisePropertyChanged(nameof(IsSystemAudioErrorVisible));
            }
        }
    }

    public bool IsSystemAudioErrorVisible => !string.IsNullOrWhiteSpace(SystemAudioErrorMessage);

    public string CurrentPartialTranscript
    {
        get => _currentPartialTranscript;
        private set
        {
            if (SetProperty(ref _currentPartialTranscript, value))
            {
                RaisePropertyChanged(nameof(HasCurrentPartialTranscript));
            }
        }
    }

    public bool HasCurrentPartialTranscript => !string.IsNullOrWhiteSpace(CurrentPartialTranscript);

    public string ElapsedSessionTime
    {
        get => _elapsedSessionTime;
        private set => SetProperty(ref _elapsedSessionTime, value);
    }

    public string ActiveOutputDeviceName
    {
        get => _activeOutputDeviceName;
        private set => SetProperty(ref _activeOutputDeviceName, value);
    }

    public string SourceAudioFormat
    {
        get => _sourceAudioFormat;
        private set => SetProperty(ref _sourceAudioFormat, value);
    }

    public string NormalizedAudioFormat
    {
        get => _normalizedAudioFormat;
        private set => SetProperty(ref _normalizedAudioFormat, value);
    }

    public string ListeningIndicatorText
    {
        get => _listeningIndicatorText;
        private set => SetProperty(ref _listeningIndicatorText, value);
    }

    public bool IsListeningIndicatorVisible
    {
        get => _isListeningIndicatorVisible;
        private set
        {
            if (SetProperty(ref _isListeningIndicatorVisible, value))
            {
                RaiseAudioCommandStateChanged();
            }
        }
    }

    public bool IsSystemAudioBusy
    {
        get => _isSystemAudioBusy;
        private set
        {
            if (SetProperty(ref _isSystemAudioBusy, value))
            {
                RaiseAudioCommandStateChanged();
            }
        }
    }

    public bool HasAcknowledgedSystemAudioConsent
    {
        get => _hasAcknowledgedSystemAudioConsent;
        set
        {
            if (SetProperty(ref _hasAcknowledgedSystemAudioConsent, value))
            {
                RaisePropertyChanged(nameof(IsSystemAudioConsentVisible));
                RaiseAudioCommandStateChanged();
            }
        }
    }

    public bool IsSystemAudioConsentVisible => !HasAcknowledgedSystemAudioConsent;

    public bool CanRefreshOutputDevices => !IsSystemAudioBusy;

    public bool CanStartSystemAudioTranscription =>
        IsProtectedContentVisible &&
        !IsSystemAudioBusy &&
        !IsListeningIndicatorVisible &&
        SelectedOutputDevice is not null &&
        HasAcknowledgedSystemAudioConsent;

    public bool CanStopSystemAudioTranscription => IsListeningIndicatorVisible || IsSystemAudioBusy;

    public bool HasTranscriptHistory => FinalTranscriptSegments.Count > 0;

    public async Task InitializeSystemAudioAsync(CancellationToken cancellationToken)
    {
        if (_hasInitializedSystemAudio)
        {
            return;
        }

        _hasInitializedSystemAudio = true;
        await RefreshOutputDevicesAsync(cancellationToken);
        ApplySystemAudioStatus(_systemAudioTranscriptionService.CurrentStatus);
    }

    public async Task RefreshOutputDevicesAsync(CancellationToken cancellationToken)
    {
        var previousSelectedDeviceId = SelectedOutputDevice?.DeviceId;
        var wasRunning = _systemAudioTranscriptionService.IsRunning;

        try
        {
            var devices = await _audioDeviceService.GetOutputDevicesAsync(cancellationToken);
            var defaultDeviceId = await _audioDeviceService.GetDefaultOutputDeviceIdAsync(cancellationToken);

            await ExecuteOnUiThreadAsync(() =>
            {
                OutputDevices.Clear();
                foreach (var device in devices)
                {
                    OutputDevices.Add(device);
                }

                var selectedDevice = devices.FirstOrDefault(device =>
                    string.Equals(device.DeviceId, previousSelectedDeviceId, StringComparison.OrdinalIgnoreCase));

                selectedDevice ??= devices.FirstOrDefault(device =>
                    string.Equals(device.DeviceId, defaultDeviceId, StringComparison.OrdinalIgnoreCase));

                selectedDevice ??= devices.FirstOrDefault(device => device.IsDefault);
                selectedDevice ??= devices.FirstOrDefault();

                SelectedOutputDevice = selectedDevice;

                if (devices.Count == 0)
                {
                    SystemAudioErrorMessage = "No active Windows output devices were found.";
                }
                else if (string.Equals(SystemAudioErrorMessage, "No active Windows output devices were found.", StringComparison.Ordinal))
                {
                    SystemAudioErrorMessage = string.Empty;
                }

                RaisePropertyChanged(nameof(HasTranscriptHistory));
                RaiseAudioCommandStateChanged();
            });

            if (wasRunning && !devices.Any(device =>
                    string.Equals(device.DeviceId, previousSelectedDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                await _systemAudioTranscriptionService.StopAsync(CancellationToken.None);
                await ExecuteOnUiThreadAsync(() =>
                {
                    SystemAudioErrorMessage = "The selected output device became unavailable. Select a different output device and start again.";
                });
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Refreshing Windows output devices failed.");
            await ExecuteOnUiThreadAsync(() =>
            {
                SystemAudioErrorMessage = "The output-device list could not be refreshed.";
            });
        }
    }

    public async Task StartSystemAudioTranscriptionAsync(CancellationToken cancellationToken)
    {
        await RefreshOutputDevicesAsync(cancellationToken);

        if (!HasAcknowledgedSystemAudioConsent)
        {
            SystemAudioErrorMessage = "Acknowledge the audio-capture notice before starting transcription.";
            return;
        }

        if (SelectedOutputDevice is null)
        {
            SystemAudioErrorMessage = "Select an active Windows output device before starting transcription.";
            return;
        }

        CurrentPartialTranscript = string.Empty;
        SystemAudioErrorMessage = string.Empty;

        try
        {
            await _systemAudioTranscriptionService.StartAsync(SelectedOutputDevice, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Starting system-audio transcription failed. DeviceId={DeviceId}, DeviceName={DeviceName}",
                SelectedOutputDevice.DeviceId,
                SelectedOutputDevice.FriendlyName);

            SystemAudioErrorMessage = exception is InvalidOperationException or NotSupportedException
                ? exception.Message
                : "System-audio transcription could not start. Review the local logs for non-sensitive diagnostics.";
        }
    }

    public async Task StopSystemAudioTranscriptionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _systemAudioTranscriptionService.StopAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Stopping system-audio transcription failed.");
            SystemAudioErrorMessage = "Stopping system-audio transcription did not complete cleanly.";
        }
        finally
        {
            CurrentPartialTranscript = string.Empty;
        }
    }

    public void ClearTranscript()
    {
        CurrentPartialTranscript = string.Empty;
        FinalTranscriptSegments.Clear();
        RaisePropertyChanged(nameof(HasTranscriptHistory));
    }

    public async Task RegenerateAnswerAsync(CancellationToken cancellationToken)
    {
        if (!CanRegenerateAnswer)
        {
            return;
        }

        await _answerCoordinator.RegenerateAsync(cancellationToken);
    }

    public void ClearAnswers()
    {
        _answerCoordinator.Reset();

        CurrentAnswer = null;
        DetectedClientQuestion = string.Empty;
        AnswerErrorMessage = string.Empty;
        AnswerLatencyText = string.Empty;
        IsAnswerGenerating = false;
        AnswerHistory.Clear();
        RaisePropertyChanged(nameof(HasAnswerHistory));
        AnswerStatusText = IsAnswerAssistConfigured
            ? "Waiting for a client question."
            : "Answer generation is off: no Groq API key is configured.";
    }

    private void OnClientQuestionDetected(string question)
    {
        _ = ExecuteOnUiThreadAsync(() =>
        {
            DetectedClientQuestion = question;
        });
    }

    private void OnAnswerSuggestionReady(AnswerSuggestion suggestion)
    {
        _ = ExecuteOnUiThreadAsync(() =>
        {
            CurrentAnswer = suggestion;
            AnswerLatencyText = suggestion.LatencyText;
            AnswerErrorMessage = string.Empty;

            AnswerHistory.Insert(0, suggestion);
            while (AnswerHistory.Count > 20)
            {
                AnswerHistory.RemoveAt(AnswerHistory.Count - 1);
            }

            RaisePropertyChanged(nameof(HasAnswerHistory));
        });
    }

    private void OnAnswerStateChanged(AnswerGenerationState state, string? errorMessage)
    {
        _ = ExecuteOnUiThreadAsync(() =>
        {
            IsAnswerGenerating = state == AnswerGenerationState.Generating;

            AnswerStatusText = state switch
            {
                AnswerGenerationState.Generating => $"Generating an answer with {AnswerModelName}...",
                AnswerGenerationState.Ready => $"Answer ready from {AnswerProviderName}.",
                AnswerGenerationState.Error => "The last answer request failed.",
                _ => IsAnswerAssistConfigured
                    ? "Waiting for a client question."
                    : "Answer generation is off: no Groq API key is configured."
            };

            AnswerErrorMessage = state == AnswerGenerationState.Error
                ? errorMessage ?? "The answer could not be generated."
                : string.Empty;
        });
    }

    public void SetLoadingState(string detail)
    {
        IsLoadingVisible = true;
        IsProtectedContentVisible = false;
        IsErrorVisible = false;
        ProtectionStatus = "Applying capture protection";
        ProtectionDetail = detail;
        StatusBrush = Brushes.Goldenrod;
        RaiseAudioCommandStateChanged();
    }

    public void ApplyProtectionResult(CaptureProtectionResult result)
    {
        CurrentAffinity = result.AppliedAffinity.ToString();
        WindowHandle = result.WindowHandle == 0
            ? "Not available"
            : $"0x{result.WindowHandle.ToString("X")}";
        NativeError = result.NativeErrorCode == 0
            ? "None"
            : result.NativeErrorCode.ToString();
        OperatingSystemVersion = result.OperatingSystemVersion;

        if (result.Success)
        {
            IsLoadingVisible = false;
            IsProtectedContentVisible = true;
            IsErrorVisible = false;
            if (result.AppliedAffinity == DisplayAffinity.None)
            {
                ProtectionStatus = "Protection disabled for development";
                ProtectionDetail = "Display-affinity protection is currently off. Use this state only for controlled comparison testing.";
                StatusBrush = Brushes.Goldenrod;
            }
            else
            {
                ProtectionStatus = "Protection verified";
                ProtectionDetail = "Sensitive content was revealed only after SetWindowDisplayAffinity and GetWindowDisplayAffinity both succeeded.";
                StatusBrush = Brushes.SeaGreen;
            }

            RaiseAudioCommandStateChanged();
            return;
        }

        IsLoadingVisible = false;
        IsProtectedContentVisible = false;
        IsErrorVisible = true;
        ProtectionStatus = "Protection failed closed";
        ProtectionDetail = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? "Protected content remains hidden because verification failed."
            : result.ErrorMessage;
        StatusBrush = Brushes.Firebrick;
        RaiseAudioCommandStateChanged();
    }

    public void UpdateRuntimeState(DateTimeOffset timestamp, int counter, int watermarkIndex)
    {
        CurrentTimestamp = timestamp.ToString("F");
        AnimatedCounter = counter;
        WatermarkText = BuildWatermark(timestamp);
        UpdateElapsedSessionTime(timestamp);

        if (_options.EnableDynamicWatermark)
        {
            WatermarkMargin = (watermarkIndex % 4) switch
            {
                0 => new Thickness(18, 18, 0, 0),
                1 => new Thickness(180, 40, 0, 0),
                2 => new Thickness(56, 120, 0, 0),
                _ => new Thickness(220, 160, 0, 0)
            };
        }
    }

    private void OnSystemAudioStatusChanged(SystemAudioTranscriptionStatus status)
    {
        _ = ExecuteOnUiThreadAsync(() => ApplySystemAudioStatus(status));
    }

    private void OnPartialTranscriptReceived(TranscriptionSegment segment)
    {
        _ = ExecuteOnUiThreadAsync(() =>
        {
            if (!string.Equals(CurrentPartialTranscript, segment.Text, StringComparison.Ordinal))
            {
                CurrentPartialTranscript = segment.Text;
            }
        });
    }

    private void OnFinalTranscriptReceived(TranscriptionSegment segment)
    {
        _ = ExecuteOnUiThreadAsync(() =>
        {
            if (FinalTranscriptSegments.Count > 0)
            {
                var lastSegment = FinalTranscriptSegments[FinalTranscriptSegments.Count - 1];
                if (string.Equals(lastSegment.Text, segment.Text, StringComparison.Ordinal) &&
                    lastSegment.StartedAt == segment.StartedAt)
                {
                    CurrentPartialTranscript = string.Empty;
                    return;
                }
            }

            AppendOrMergeFinalTranscript(segment);
            CurrentPartialTranscript = string.Empty;
            RaisePropertyChanged(nameof(HasTranscriptHistory));
        });
    }

    private void AppendOrMergeFinalTranscript(TranscriptionSegment segment)
    {
        if (FinalTranscriptSegments.Count == 0)
        {
            FinalTranscriptSegments.Add(segment);
            return;
        }

        var lastSegment = FinalTranscriptSegments[FinalTranscriptSegments.Count - 1];
        var gap = segment.StartedAt - lastSegment.ReceivedAt;
        if (gap > _transcriptParagraphPauseThreshold)
        {
            FinalTranscriptSegments.Add(segment);
            return;
        }

        var mergedText = string.Concat(
            lastSegment.Text.TrimEnd(),
            lastSegment.Text.EndsWith(" ", StringComparison.Ordinal) ? string.Empty : " ",
            segment.Text.TrimStart());

        double? mergedConfidence = lastSegment.Confidence.HasValue && segment.Confidence.HasValue
            ? (lastSegment.Confidence.Value + segment.Confidence.Value) / 2d
            : lastSegment.Confidence ?? segment.Confidence;

        FinalTranscriptSegments[FinalTranscriptSegments.Count - 1] = lastSegment with
        {
            Text = mergedText,
            ReceivedAt = segment.ReceivedAt,
            Confidence = mergedConfidence
        };
    }

    private void ApplySystemAudioStatus(SystemAudioTranscriptionStatus status)
    {
        SystemAudioCaptureStatus = status.CaptureStatusText;
        SystemAudioConnectionStatus = status.ConnectionStatusText;
        SystemAudioErrorMessage = status.ErrorMessage ?? (OutputDevices.Count == 0
            ? "No active Windows output devices were found."
            : string.Empty);
        ActiveOutputDeviceName = status.DeviceName ?? SelectedOutputDevice?.FriendlyName ?? "No active output device selected.";
        SourceAudioFormat = status.SourceFormatDescription ?? "Pending";
        NormalizedAudioFormat = status.NormalizedFormatDescription ?? "16 kHz, PCM 16-bit, mono";
        _systemAudioSessionStartedAt = status.StartedAt;
        IsListeningIndicatorVisible = status.IsListening;
        IsSystemAudioBusy =
            status.CaptureState is AudioCaptureState.Initializing or AudioCaptureState.Stopping ||
            status.TranscriptionState is TranscriptionState.Connecting or TranscriptionState.Reconnecting or TranscriptionState.Stopping;
        ListeningIndicatorText = status.IsListening
            ? "Listening to system audio"
            : "Not listening";

        if (!status.IsListening && status.TranscriptionState is TranscriptionState.Stopped or TranscriptionState.Error)
        {
            CurrentPartialTranscript = string.Empty;
        }

        if (!status.IsListening && !IsSystemAudioBusy)
        {
            UpdateElapsedSessionTime(DateTimeOffset.Now);
        }

        RaiseAudioCommandStateChanged();
    }

    private void RaiseAudioCommandStateChanged()
    {
        RaisePropertyChanged(nameof(CanRefreshOutputDevices));
        RaisePropertyChanged(nameof(CanStartSystemAudioTranscription));
        RaisePropertyChanged(nameof(CanStopSystemAudioTranscription));
    }

    private async Task ExecuteOnUiThreadAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        await dispatcher.InvokeAsync(action);
    }

    private void UpdateElapsedSessionTime(DateTimeOffset timestamp)
    {
        if (_systemAudioSessionStartedAt is not null && (IsListeningIndicatorVisible || IsSystemAudioBusy))
        {
            var elapsed = timestamp - _systemAudioSessionStartedAt.Value;
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }

            ElapsedSessionTime = elapsed.ToString(@"hh\:mm\:ss");
            return;
        }

        ElapsedSessionTime = DefaultElapsedSessionTime;
    }

    private string BuildWatermark(DateTimeOffset timestamp)
    {
        return $"{_sessionContext.UserName} | {timestamp:yyyy-MM-dd HH:mm:ss} | {_sessionContext.DeviceName} | Session {_sessionContext.SessionIdentifier}";
    }
}
