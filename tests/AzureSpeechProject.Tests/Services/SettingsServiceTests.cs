using AzureSpeechProject.Constants;
using AzureSpeechProject.Models;
using AzureSpeechProject.Services;
using AzureSpeechProject.Tests.TestDoubles;

namespace AzureSpeechProject.Tests.Services;

public sealed class SettingsServiceTests : IDisposable
{
    private const string SecretKey = "0123456789abcdef-test-key";

    private readonly TempDirectory _directory = new();
    private readonly RecordingLogger _logger = new();

    private string SettingsFile => Path.Combine(_directory.Path, "settings.json");

    [Fact]
    public async Task LoadSettingsAsync_AfterSave_ReturnsSavedValuesWithDecryptedKey()
    {
        // Arrange
        var service = CreateService();
        var saved = CreateSettings();
        await service.SaveSettingsAsync(saved, TestContext.Current.CancellationToken);

        // Act
        var loaded = await CreateService().LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(saved.Region, loaded.Region);
        Assert.Equal(SecretKey, loaded.Key);
        Assert.Equal(saved.SpeechLanguage, loaded.SpeechLanguage);
        Assert.Equal(saved.SampleRate, loaded.SampleRate);
        Assert.Equal(saved.BitsPerSample, loaded.BitsPerSample);
        Assert.Equal(saved.Channels, loaded.Channels);
        Assert.Equal(saved.OutputDirectory, loaded.OutputDirectory);
    }

    [Fact]
    public async Task SaveSettingsAsync_WithKey_NeverWritesKeyInPlainTextToFileOrLog()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings(), TestContext.Current.CancellationToken);
        await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        var fileContent = await File.ReadAllTextAsync(SettingsFile, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(SecretKey, fileContent, StringComparison.Ordinal);
        Assert.Contains("encryptedKey", fileContent, StringComparison.Ordinal);
        Assert.DoesNotContain(_logger.Messages, message => message.Contains(SecretKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadSettingsAsync_WhenFileMissing_CreatesFileWithDefaults()
    {
        // Arrange
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(SettingsFile));
        Assert.Equal(string.Empty, loaded.Region);
        Assert.Equal(string.Empty, loaded.Key);
        Assert.Equal(AudioConstants.DefaultSampleRate, loaded.SampleRate);
        Assert.Equal(AudioConstants.DefaultBitsPerSample, loaded.BitsPerSample);
        Assert.Equal(AudioConstants.DefaultChannels, loaded.Channels);
        Assert.Equal(PathConstants.DefaultOutputDirectory, loaded.OutputDirectory);
    }

    [Fact]
    public async Task LoadSettingsAsync_WithCorruptJson_ReturnsDefaults()
    {
        // Arrange
        await File.WriteAllTextAsync(SettingsFile, "{ this is not json", TestContext.Current.CancellationToken);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(string.Empty, loaded.Region);
        Assert.Equal(string.Empty, loaded.Key);
        Assert.Equal(AudioConstants.DefaultSampleRate, loaded.SampleRate);
    }

    [Fact]
    public async Task LoadSettingsAsync_WithUndecryptableKey_KeepsOtherValuesAndReturnsEmptyKey()
    {
        // Arrange
        const string json = """
            {
              "region": "westeurope",
              "encryptedKey": "bm90IGEgRFBBUEkgYmxvYg==",
              "speechLanguage": "en-US",
              "sampleRate": 16000,
              "bitsPerSample": 16,
              "channels": 1,
              "outputDirectory": "C:\\Transcripts"
            }
            """;
        await File.WriteAllTextAsync(SettingsFile, json, TestContext.Current.CancellationToken);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("westeurope", loaded.Region);
        Assert.Equal(string.Empty, loaded.Key);
        Assert.Equal(@"C:\Transcripts", loaded.OutputDirectory);
    }

    public void Dispose() => _directory.Dispose();

    private SettingsService CreateService() => new(_logger, _directory.Path);

    private AppSettings CreateSettings() => new()
    {
        Region = "westeurope",
        Key = SecretKey,
        SpeechLanguage = "en-US",
        SampleRate = 16000,
        BitsPerSample = 16,
        Channels = 1,
        OutputDirectory = Path.Combine(_directory.Path, "Transcripts")
    };
}
