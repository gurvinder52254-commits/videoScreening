using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScreenShareProtectedApp.Desktop.Assistance;
using ScreenShareProtectedApp.Desktop.Audio;
using ScreenShareProtectedApp.Desktop.Audio.Capture;
using ScreenShareProtectedApp.Desktop.Audio.Devices;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop;
using ScreenShareProtectedApp.Desktop.Logging;
using ScreenShareProtectedApp.Desktop.Security;
using ScreenShareProtectedApp.Desktop.Services;
using ScreenShareProtectedApp.Desktop.ViewModels;
using ScreenShareProtectedApp.Desktop.Views;

namespace ScreenShareProtectedApp.Desktop.Configuration;

public static class AppHostExtensions
{
    public static IServiceCollection AddScreenShareProtectedApplication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<ApplicationOptions>(configuration.GetSection(ApplicationOptions.SectionName));
        services.Configure<SystemAudioTranscriptionOptions>(configuration.GetSection(SystemAudioTranscriptionOptions.SectionName));
        services.Configure<GroqOptions>(configuration.GetSection(GroqOptions.SectionName));

        services.AddHttpClient(GroqOptions.HttpClientName);

        services.AddSingleton<SessionContext>();
        services.AddSingleton<OperatingSystemService>();
        services.AddSingleton<ICaptureProtectionService, WindowsCaptureProtectionService>();
        services.AddSingleton<IWindowManager, WindowManager>();
        services.AddSingleton<IAudioDeviceService, WindowsAudioDeviceService>();
        services.AddSingleton<ISystemAudioCaptureService, WasapiLoopbackCaptureService>();
        services.AddSingleton<IAudioFormatNormalizer, AudioFormatNormalizer>();
        services.AddSingleton<IRealtimeTranscriptionService>(static serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<SystemAudioTranscriptionOptions>>().Value;

            if (string.Equals(options.Provider, "GroqWhisper", StringComparison.OrdinalIgnoreCase))
            {
                var groqOptions = serviceProvider.GetRequiredService<IOptions<GroqOptions>>().Value;
                if (groqOptions.HasApiKey)
                {
                    return ActivatorUtilities.CreateInstance<GroqWhisperRealtimeTranscriptionService>(serviceProvider);
                }

                if (!groqOptions.FallbackToOfflineWhenApiKeyMissing)
                {
                    return ActivatorUtilities.CreateInstance<GroqWhisperRealtimeTranscriptionService>(serviceProvider);
                }

                // Surfaced rather than silent: the provider name shown in the UI changes to the offline
                // recognizer, and this warning names the setting that needs to be supplied.
                serviceProvider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(AppHostExtensions))
                    .LogWarning(
                        "SystemAudioTranscription:Provider is GroqWhisper but no Groq API key is configured. " +
                        "Falling back to the offline recognizer. Set SCREENSHAREPROTECTEDAPP_Groq__ApiKey to use Groq.");

                return ActivatorUtilities.CreateInstance<VoskRealtimeTranscriptionService>(serviceProvider);
            }

            if (string.Equals(options.Provider, "SystemSpeech", StringComparison.OrdinalIgnoreCase))
            {
                return ActivatorUtilities.CreateInstance<SystemSpeechRealtimeTranscriptionService>(serviceProvider);
            }

            if (string.Equals(options.Provider, "FakeDevelopment", StringComparison.OrdinalIgnoreCase))
            {
                return ActivatorUtilities.CreateInstance<FakeRealtimeTranscriptionService>(serviceProvider);
            }

            return ActivatorUtilities.CreateInstance<VoskRealtimeTranscriptionService>(serviceProvider);
        });
        services.AddSingleton<ISystemAudioTranscriptionService, SystemAudioTranscriptionService>();

        services.AddSingleton<IQuestionDetector, QuestionDetector>();
        services.AddSingleton<IAnswerGenerationService, GroqAnswerGenerationService>();
        services.AddSingleton<IClientQuestionAnswerCoordinator, ClientQuestionAnswerCoordinator>();

        services.AddTransient<MainViewModel>();
        services.AddTransient<ProtectedSecondaryWindowViewModel>();

        services.AddTransient<MainWindow>();
        services.AddTransient<ProtectedSecondaryWindow>();
        services.AddTransient<UnprotectedTestWindow>();

        return services;
    }
}
