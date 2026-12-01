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
        Assert.Equal(saved.MicrophoneDeviceName, loaded.MicrophoneDeviceName);
        Assert.Equal(MicrophoneStandbyMode.Always, loaded.MicrophoneStandby);
    }

    [Fact]
    public async Task LoadSettingsAsync_FileFromOlderVersionWithoutMicrophone_UsesSystemDefaultMicrophone()
    {
        // Arrange
        await WriteSettingsFileAsync(sampleRate: 16000, bitsPerSample: 16, channels: 1);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(string.Empty, loaded.MicrophoneDeviceName);
        Assert.Equal(MicrophoneStandbyMode.Automatic, loaded.MicrophoneStandby);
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
    public async Task LoadSettingsAsync_WhenFileMissing_ReturnsDefaultsWithoutCreatingFile()
    {
        // Arrange
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(File.Exists(SettingsFile));
        Assert.Equal(string.Empty, loaded.Region);
        Assert.Equal(string.Empty, loaded.Key);
        Assert.Equal(AudioConstants.DefaultSampleRate, loaded.SampleRate);
        Assert.Equal(AudioConstants.DefaultBitsPerSample, loaded.BitsPerSample);
        Assert.Equal(AudioConstants.DefaultChannels, loaded.Channels);
        Assert.Equal(PathConstants.DefaultOutputDirectory, loaded.OutputDirectory);
    }

    [Fact]
    public async Task LoadSettingsAsync_CalledAgain_ReturnsCachedSettingsWithoutRereadingFile()
    {
        // Arrange
        var service = CreateService();
        await WriteSettingsFileAsync(sampleRate: 16000, bitsPerSample: 16, channels: 1);
        await service.LoadSettingsAsync(TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(SettingsFile, "{ \"region\": \"changed-on-disk\" }",
            TestContext.Current.CancellationToken);

        // Act
        var second = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("westeurope", second.Region);
    }

    [Fact]
    public async Task LoadSettingsAsync_CallerMutatesResult_DoesNotChangeCachedSettings()
    {
        // Arrange
        var service = CreateService();
        await service.SaveSettingsAsync(CreateSettings(), TestContext.Current.CancellationToken);
        var first = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Act
        first.Region = "mutated";
        var second = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("westeurope", second.Region);
    }

    [Fact]
    public async Task LoadSettingsAsync_AfterSave_ReturnsSavedSettingsEvenIfFileIsGone()
    {
        // Arrange
        var service = CreateService();
        await service.SaveSettingsAsync(CreateSettings(), TestContext.Current.CancellationToken);
        File.Delete(SettingsFile);

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("westeurope", loaded.Region);
        Assert.Equal(SecretKey, loaded.Key);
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

    [Theory]
    [InlineData(44100, 16, 1)]
    [InlineData(48000, 16, 1)]
    [InlineData(16000, 24, 1)]
    [InlineData(16000, 8, 1)]
    [InlineData(16000, 16, 2)]
    public async Task LoadSettingsAsync_WithFormatAzurePushStreamRejects_FallsBackToDefaultFormat(
        int sampleRate, int bitsPerSample, int channels)
    {
        // Arrange
        await WriteSettingsFileAsync(sampleRate, bitsPerSample, channels);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(loaded.SampleRate, AudioConstants.SupportedSampleRates);
        Assert.Contains(loaded.BitsPerSample, AudioConstants.SupportedBitsPerSample);
        Assert.Contains(loaded.Channels, AudioConstants.SupportedChannels);
        Assert.Equal("westeurope", loaded.Region);
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(16000)]
    public async Task LoadSettingsAsync_WithSupportedSampleRate_KeepsIt(int sampleRate)
    {
        // Arrange
        await WriteSettingsFileAsync(sampleRate, bitsPerSample: 16, channels: 1);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(sampleRate, loaded.SampleRate);
    }

    [Theory]
    [InlineData("\"keepMicrophoneReady\": true", nameof(MicrophoneStandbyMode.Always))]
    [InlineData("\"keepMicrophoneReady\": false", nameof(MicrophoneStandbyMode.Automatic))]
    [InlineData("\"microphoneStandby\": \"Never\"", nameof(MicrophoneStandbyMode.Never))]
    [InlineData("\"microphoneStandby\": \"Always\", \"keepMicrophoneReady\": false", nameof(MicrophoneStandbyMode.Always))]
    [InlineData("\"microphoneStandby\": \"Sometimes\"", nameof(MicrophoneStandbyMode.Automatic))]
    public async Task LoadSettingsAsync_StandbySettingFromAnyVersion_MapsToStandbyMode(string jsonFragment, string expectedMode)
    {
        // Arrange: versions with the "Keep microphone ready" check box stored a bool; newer ones store the mode.
        await File.WriteAllTextAsync(SettingsFile,
            $"{{ \"region\": \"westeurope\", \"sampleRate\": 16000, \"bitsPerSample\": 16, \"channels\": 1, {jsonFragment} }}",
            TestContext.Current.CancellationToken);
        var service = CreateService();

        // Act
        var loaded = await service.LoadSettingsAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Enum.Parse<MicrophoneStandbyMode>(expectedMode), loaded.MicrophoneStandby);
    }

    [Fact]
    public async Task SaveSettingsAsync_StandbyMode_IsStoredAsReadableNameWithoutLegacyFlag()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings(), TestContext.Current.CancellationToken);

        // Assert
        var json = await File.ReadAllTextAsync(SettingsFile, TestContext.Current.CancellationToken);
        Assert.Contains("\"microphoneStandby\": \"Always\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("keepMicrophoneReady", json, StringComparison.Ordinal);
    }

    public void Dispose() => _directory.Dispose();

    private Task WriteSettingsFileAsync(int sampleRate, int bitsPerSample, int channels)
    {
        var json = $$"""
            {
              "region": "westeurope",
              "encryptedKey": "",
              "speechLanguage": "en-US",
              "sampleRate": {{sampleRate}},
              "bitsPerSample": {{bitsPerSample}},
              "channels": {{channels}},
              "outputDirectory": "C:\\Transcripts"
            }
            """;
        return File.WriteAllTextAsync(SettingsFile, json, TestContext.Current.CancellationToken);
    }

    private SettingsService CreateService() => new(_logger, _directory.Path);

    private AppSettings CreateSettings() => new()
    {
        Region = "westeurope",
        Key = SecretKey,
        SpeechLanguage = "en-US",
        SampleRate = 16000,
        BitsPerSample = 16,
        Channels = 1,
        OutputDirectory = Path.Combine(_directory.Path, "Transcripts"),
        MicrophoneDeviceName = "Headset Microphone (USB Audio)",
        MicrophoneStandby = MicrophoneStandbyMode.Always
    };
}
