using System.Text;
using System.Text.Json;
using AzureSpeechProject.Constants;
using AzureSpeechProject.Models;
using AzureSpeechProject.Services;
using AzureSpeechProject.Tests.TestDoubles;

namespace AzureSpeechProject.Tests.Services;

public sealed class TranscriptFileServiceTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly RecordingLogger _logger = new();

    private string OutputDirectory => Path.Combine(_directory.Path, "Transcripts");

    [Theory]
    [InlineData(nameof(TranscriptFormat.Text), ".txt")]
    [InlineData(nameof(TranscriptFormat.Json), ".json")]
    [InlineData(nameof(TranscriptFormat.Srt), ".srt")]
    public async Task SaveTranscriptAsync_ForFormat_WritesFileWithMatchingExtensionToOutputDirectory(
        string formatName, string expectedExtension)
    {
        // Arrange (TranscriptFormat is internal, so a public theory receives its name)
        var format = Enum.Parse<TranscriptFormat>(formatName);
        var service = await CreateServiceAsync();

        // Act
        var path = await service.SaveTranscriptAsync(CreateDocument("Hello"), format, null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(File.Exists(path));
        Assert.Equal(OutputDirectory, Path.GetDirectoryName(path));
        Assert.Equal(expectedExtension, Path.GetExtension(path));
        Assert.StartsWith(FileConstants.DefaultTranscriptPrefix + "_", Path.GetFileName(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveTranscriptAsync_WithTranslationLanguage_PutsLanguageInFileName()
    {
        // Arrange
        var service = await CreateServiceAsync();

        // Act
        var path = await service.SaveTranscriptAsync(CreateDocument("Ciao"), TranscriptFormat.Text, "it",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith($"{FileConstants.DefaultTranscriptPrefix}_it_", Path.GetFileName(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveTranscriptAsync_Json_WritesReadableNonAsciiTextAndRoundTrips()
    {
        // Arrange
        var service = await CreateServiceAsync();
        const string text = "Привет, мир — 你好";

        // Act
        var path = await service.SaveTranscriptAsync(CreateDocument(text), TranscriptFormat.Json, null,
            TestContext.Current.CancellationToken);

        // Assert
        var json = await File.ReadAllTextAsync(path, Encoding.UTF8, TestContext.Current.CancellationToken);
        Assert.Contains(text, json, StringComparison.Ordinal);
        using var parsed = JsonDocument.Parse(json);
        var firstSegment = parsed.RootElement.GetProperty("Segments")[0];
        Assert.Equal(text, firstSegment.GetProperty("Text").GetString());
    }

    [Fact]
    public async Task SaveTranscriptAsync_Srt_WritesSrtBody()
    {
        // Arrange
        var service = await CreateServiceAsync();

        // Act
        var path = await service.SaveTranscriptAsync(CreateDocument("Hello"), TranscriptFormat.Srt, null,
            TestContext.Current.CancellationToken);

        // Assert
        var content = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.StartsWith($"1{Environment.NewLine}00:00:00,000 --> 00:00:02,000{Environment.NewLine}Hello",
            content, StringComparison.Ordinal);
    }

    public void Dispose() => _directory.Dispose();

    private async Task<TranscriptFileService> CreateServiceAsync()
    {
        var settingsService = new SettingsService(_logger, _directory.Path);
        await settingsService.SaveSettingsAsync(new AppSettings { OutputDirectory = OutputDirectory },
            TestContext.Current.CancellationToken);
        return new TranscriptFileService(_logger, settingsService);
    }

    private static TranscriptionDocument CreateDocument(string text)
    {
        var document = new TranscriptionDocument { IncludeTimestamps = true };
        document.Segments.Add(new TranscriptionSegment
        {
            Text = text,
            Timestamp = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Local),
            Duration = TimeSpan.FromSeconds(2)
        });
        return document;
    }
}
