using AzureSpeechProject.Services;
using Microsoft.Extensions.Time.Testing;

namespace AzureSpeechProject.Tests.Services;

public sealed class StreamReadinessDetectorTests
{
    // 16 kHz, 16-bit, mono: 32 000 bytes per second, 1 600 bytes per 50 ms buffer.
    private const int BytesPerSecond = 32000;
    private const int ChunkBytes = 1600;
    private static readonly TimeSpan ChunkInterval = TimeSpan.FromMilliseconds(50);

    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void OnData_SteadyRealTimeStream_BecomesReadyAfterOneSecondNotBefore()
    {
        // Arrange
        var detector = new StreamReadinessDetector(_clock, BytesPerSecond);

        // Act
        var readyAfterHalfSecond = Feed(detector, chunks: 10);
        var readyAfterOneSecond = Feed(detector, chunks: 11);

        // Assert
        Assert.False(readyAfterHalfSecond);
        Assert.True(readyAfterOneSecond);
    }

    [Fact]
    public void OnData_SingleChunkThenTrickle_StaysNotReady()
    {
        // Arrange: a wireless headset sends one buffer, then only one buffer every 0.5 s while it wakes up.
        var detector = new StreamReadinessDetector(_clock, BytesPerSecond);

        // Act
        var ready = false;
        for (var i = 0; i < 8; i++)
        {
            ready = detector.OnData(ChunkBytes);
            _clock.Advance(TimeSpan.FromMilliseconds(500));
        }

        // Assert
        Assert.False(ready);
    }

    [Fact]
    public void OnData_TrickleThenRealTimeStream_BecomesReadyOnceFlowIsSteady()
    {
        // Arrange
        var detector = new StreamReadinessDetector(_clock, BytesPerSecond);
        for (var i = 0; i < 4; i++)
        {
            detector.OnData(ChunkBytes);
            _clock.Advance(TimeSpan.FromMilliseconds(500));
        }

        // Act
        var ready = Feed(detector, chunks: 21);

        // Assert
        Assert.True(ready);
    }

    [Fact]
    public void OnData_OneLargeBurst_IsNotReadyWithoutOneSecondOfObservation()
    {
        // Arrange
        var detector = new StreamReadinessDetector(_clock, BytesPerSecond);

        // Act
        var ready = detector.OnData(BytesPerSecond * 2);

        // Assert
        Assert.False(ready);
    }

    private bool Feed(StreamReadinessDetector detector, int chunks)
    {
        var ready = false;
        for (var i = 0; i < chunks; i++)
        {
            ready = detector.OnData(ChunkBytes);
            _clock.Advance(ChunkInterval);
        }

        return ready;
    }
}
