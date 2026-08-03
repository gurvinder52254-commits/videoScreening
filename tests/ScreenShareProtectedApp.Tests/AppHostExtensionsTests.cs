using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScreenShareProtectedApp.Desktop.Assistance;
using ScreenShareProtectedApp.Desktop.Audio.Transcription;
using ScreenShareProtectedApp.Desktop.Configuration;

namespace ScreenShareProtectedApp.Tests;

public sealed class AppHostExtensionsTests
{
    [Fact]
    public void AddScreenShareProtectedApplication_UsesVoskProvider_WhenConfigured()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "Vosk"
            })
            .Build();

        services.AddLogging();
        services.AddScreenShareProtectedApplication(configuration);

        using var serviceProvider = services.BuildServiceProvider();
        var transcriptionService = serviceProvider.GetRequiredService<IRealtimeTranscriptionService>();

        Assert.IsType<VoskRealtimeTranscriptionService>(transcriptionService);
    }

    [Fact]
    public void AddScreenShareProtectedApplication_UsesSystemSpeechProvider_WhenConfigured()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "SystemSpeech"
            })
            .Build();

        services.AddLogging();
        services.AddScreenShareProtectedApplication(configuration);

        using var serviceProvider = services.BuildServiceProvider();
        var transcriptionService = serviceProvider.GetRequiredService<IRealtimeTranscriptionService>();

        Assert.IsType<SystemSpeechRealtimeTranscriptionService>(transcriptionService);
    }

    [Fact]
    public async Task AddScreenShareProtectedApplication_UsesGroqWhisper_WhenAnApiKeyIsConfigured()
    {
        await using var serviceProvider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "GroqWhisper",
            [$"{GroqOptions.SectionName}:ApiKey"] = "test-key"
        });

        Assert.IsType<GroqWhisperRealtimeTranscriptionService>(
            serviceProvider.GetRequiredService<IRealtimeTranscriptionService>());
    }

    [Fact]
    public async Task AddScreenShareProtectedApplication_FallsBackToOfflineProvider_WhenGroqKeyIsMissing()
    {
        await using var serviceProvider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "GroqWhisper"
        });

        Assert.IsType<VoskRealtimeTranscriptionService>(
            serviceProvider.GetRequiredService<IRealtimeTranscriptionService>());
    }

    [Fact]
    public async Task AddScreenShareProtectedApplication_HonoursDisabledFallback_WhenGroqKeyIsMissing()
    {
        await using var serviceProvider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "GroqWhisper",
            [$"{GroqOptions.SectionName}:FallbackToOfflineWhenApiKeyMissing"] = "false"
        });

        Assert.IsType<GroqWhisperRealtimeTranscriptionService>(
            serviceProvider.GetRequiredService<IRealtimeTranscriptionService>());
    }

    [Fact]
    public async Task AddScreenShareProtectedApplication_RegistersTheAnswerAssistPipeline()
    {
        await using var serviceProvider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "FakeDevelopment",
            [$"{GroqOptions.SectionName}:ApiKey"] = "test-key"
        });

        Assert.IsType<QuestionDetector>(serviceProvider.GetRequiredService<IQuestionDetector>());
        Assert.IsType<GroqAnswerGenerationService>(serviceProvider.GetRequiredService<IAnswerGenerationService>());
        Assert.IsType<ClientQuestionAnswerCoordinator>(
            serviceProvider.GetRequiredService<IClientQuestionAnswerCoordinator>());
        Assert.True(serviceProvider.GetRequiredService<IAnswerGenerationService>().IsConfigured);
    }

    [Fact]
    public async Task AnswerGeneration_ReportsUnconfigured_WhenNoApiKeyIsSupplied()
    {
        await using var serviceProvider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "FakeDevelopment"
        });

        Assert.False(serviceProvider.GetRequiredService<IAnswerGenerationService>().IsConfigured);
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        services.AddLogging();
        services.AddScreenShareProtectedApplication(configuration);

        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddScreenShareProtectedApplication_UsesFakeProvider_WhenConfigured()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{SystemAudioTranscriptionOptions.SectionName}:Provider"] = "FakeDevelopment"
            })
            .Build();

        services.AddLogging();
        services.AddScreenShareProtectedApplication(configuration);

        using var serviceProvider = services.BuildServiceProvider();
        var transcriptionService = serviceProvider.GetRequiredService<IRealtimeTranscriptionService>();

        Assert.IsType<FakeRealtimeTranscriptionService>(transcriptionService);
    }
}
