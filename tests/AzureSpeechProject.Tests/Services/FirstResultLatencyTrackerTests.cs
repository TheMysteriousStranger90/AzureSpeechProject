using AzureSpeechProject.Services;
using AzureSpeechProject.Tests.TestDoubles;
using Microsoft.Extensions.Time.Testing;

namespace AzureSpeechProject.Tests.Services;

public sealed class FirstResultLatencyTrackerTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public void OnInterimAndOnFinal_CalledRepeatedly_LogEachFirstOccurrenceOnceWithElapsedTime()
    {
        // Arrange
        var tracker = new FirstResultLatencyTracker(_logger, _clock, "Transcription");
        tracker.Start();

        // Act
        _clock.Advance(TimeSpan.FromSeconds(1.5));
        tracker.OnInterim();
        _clock.Advance(TimeSpan.FromSeconds(1));
        tracker.OnInterim();
        _clock.Advance(TimeSpan.FromSeconds(4));
        tracker.OnFinal();
        tracker.OnFinal();

        // Assert
        Assert.Equal(
            ["⏱️ Transcription: first live text after 1.5 s", "⏱️ Transcription: first final phrase after 6.5 s"],
            _logger.Messages);
    }

    [Fact]
    public void Start_NewSession_LogsFirstResultsAgain()
    {
        // Arrange
        var tracker = new FirstResultLatencyTracker(_logger, _clock, "Translation");
        tracker.Start();
        tracker.OnFinal();

        // Act
        tracker.Start();
        _clock.Advance(TimeSpan.FromSeconds(2));
        tracker.OnFinal();

        // Assert
        Assert.Equal(
            ["⏱️ Translation: first final phrase after 0.0 s", "⏱️ Translation: first final phrase after 2.0 s"],
            _logger.Messages);
    }
}
