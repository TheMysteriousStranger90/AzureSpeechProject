using AzureSpeechProject.Logger;
using AzureSpeechProject.Tests.TestDoubles;
using Microsoft.Extensions.Time.Testing;

namespace AzureSpeechProject.Tests.Logger;

public sealed class FileLoggerTests : IDisposable
{
    private static readonly DateTimeOffset Morning = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);

    private readonly TempDirectory _directory = new();
    private readonly FakeTimeProvider _clock = CreateClock();

    [Fact]
    public void Log_InfoMessage_WritesTimestampedLineToTodaysFileOnDispose()
    {
        // Arrange
        var logger = CreateLogger(LogLevel.Info);

        // Act
        logger.Log(LogLevel.Info, "Recording started");
        logger.Dispose();

        // Assert
        var lines = File.ReadAllLines(LogFile("20261201"));
        Assert.Equal(["[2026-12-01 09:30:00] [INF] Recording started"], lines);
    }

    [Fact]
    public void Log_BelowMinimumLevel_IsNotWritten()
    {
        // Arrange
        var logger = CreateLogger(LogLevel.Info);

        // Act
        logger.Log(LogLevel.Debug, "noisy detail");
        logger.Log(LogLevel.Warning, "something odd");
        logger.Dispose();

        // Assert
        var lines = File.ReadAllLines(LogFile("20261201"));
        Assert.Equal(["[2026-12-01 09:30:00] [WRN] something odd"], lines);
    }

    [Fact]
    public void Log_AfterMidnight_WritesToNextDaysFile()
    {
        // Arrange
        var logger = CreateLogger(LogLevel.Info);
        logger.Log(LogLevel.Info, "before midnight");

        // Act
        _clock.Advance(TimeSpan.FromHours(15));
        logger.Log(LogLevel.Info, "after midnight");
        logger.Dispose();

        // Assert
        Assert.Equal(["[2026-12-01 09:30:00] [INF] before midnight"], File.ReadAllLines(LogFile("20261201")));
        Assert.Equal(["[2026-12-02 00:30:00] [INF] after midnight"], File.ReadAllLines(LogFile("20261202")));
    }

    [Fact]
    public void Log_AfterDispose_IsIgnoredWithoutThrowing()
    {
        // Arrange
        var logger = CreateLogger(LogLevel.Info);
        logger.Dispose();

        // Act
        logger.Log(LogLevel.Info, "too late");

        // Assert
        Assert.False(File.Exists(LogFile("20261201")));
    }

    public void Dispose() => _directory.Dispose();

    private static FakeTimeProvider CreateClock()
    {
        var clock = new FakeTimeProvider(Morning);
        clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        return clock;
    }

    private FileLogger CreateLogger(LogLevel minimumLevel) => new(_directory.Path, _clock, minimumLevel);

    private string LogFile(string date) => Path.Combine(_directory.Path, $"azure_speech_{date}.log");
}
