using AzureSpeechProject.Models;

namespace AzureSpeechProject.Tests.Models;

public sealed class TranscriptionDocumentTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Local);

    [Fact]
    public void GetTextTranscript_WithTimestamps_WritesOneTimestampedLinePerSegment()
    {
        // Arrange
        var document = CreateDocument(includeTimestamps: true,
            Segment("First", Start, TimeSpan.FromSeconds(1)),
            Segment("Second", Start.AddSeconds(5), TimeSpan.FromSeconds(1), speakerId: "Guest-2"));

        // Act
        var text = document.GetTextTranscript();

        // Assert
        Assert.Equal(
            $"[10:00:00] First{Environment.NewLine}[10:00:05] Speaker Guest-2: Second",
            text);
    }

    [Fact]
    public void GetTextTranscript_WithoutTimestamps_WritesPlainLines()
    {
        // Arrange
        var document = CreateDocument(includeTimestamps: false,
            Segment("First", Start, TimeSpan.FromSeconds(1)),
            Segment("Second", Start.AddSeconds(5), TimeSpan.FromSeconds(1)));

        // Act
        var text = document.GetTextTranscript();

        // Assert
        Assert.Equal($"First{Environment.NewLine}Second", text);
    }

    [Fact]
    public void GetSrtTranscript_MultipleSegments_NumbersFromOneAndTimesRelativeToFirstSegment()
    {
        // Arrange
        var document = CreateDocument(includeTimestamps: true,
            Segment("First", Start, TimeSpan.FromMilliseconds(1500)),
            Segment("Second", Start.AddSeconds(65), TimeSpan.FromMilliseconds(2250), speakerId: "Guest-1"));

        // Act
        var srt = document.GetSrtTranscript();

        // Assert
        var expected = string.Join(Environment.NewLine,
            "1",
            "00:00:00,000 --> 00:00:01,500",
            "First",
            "",
            "2",
            "00:01:05,000 --> 00:01:07,250",
            "Speaker Guest-1: Second",
            "",
            "");
        Assert.Equal(expected, srt);
    }

    [Fact]
    public void GetSrtTranscript_NoSegments_ReturnsEmptyString()
    {
        // Arrange
        var document = CreateDocument(includeTimestamps: true);

        // Act
        var srt = document.GetSrtTranscript();

        // Assert
        Assert.Equal(string.Empty, srt);
    }

    private static TranscriptionDocument CreateDocument(bool includeTimestamps, params TranscriptionSegment[] segments)
    {
        var document = new TranscriptionDocument { IncludeTimestamps = includeTimestamps, StartTime = Start };
        foreach (var segment in segments)
        {
            document.Segments.Add(segment);
        }

        return document;
    }

    private static TranscriptionSegment Segment(string text, DateTime timestamp, TimeSpan duration,
        string? speakerId = null) =>
        new() { Text = text, Timestamp = timestamp, Duration = duration, SpeakerId = speakerId };
}
