using AzureSpeechProject.Models;

namespace AzureSpeechProject.Tests.Models;

public sealed class TranscriptionSegmentTests
{
    private static readonly DateTime At = new(2026, 12, 1, 10, 15, 30, DateTimeKind.Local);

    [Theory]
    [InlineData(true, null, "[10:15:30] Hello")]
    [InlineData(false, null, "Hello")]
    [InlineData(true, "Guest-1", "[10:15:30] Speaker Guest-1: Hello")]
    [InlineData(false, "Guest-1", "Speaker Guest-1: Hello")]
    public void ToFormattedString_ForTimestampAndSpeakerCombination_FormatsExpectedLine(
        bool includeTimestamps, string? speakerId, string expected)
    {
        // Arrange
        var segment = new TranscriptionSegment { Text = "Hello", Timestamp = At, SpeakerId = speakerId };

        // Act
        var line = segment.ToFormattedString(includeTimestamps);

        // Assert
        Assert.Equal(expected, line);
    }
}
