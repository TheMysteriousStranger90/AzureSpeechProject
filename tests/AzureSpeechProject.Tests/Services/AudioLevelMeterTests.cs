using AzureSpeechProject.Services;

namespace AzureSpeechProject.Tests.Services;

public sealed class AudioLevelMeterTests
{
    [Fact]
    public void Measure_Silence_ReturnsMinimumLevel()
    {
        // Arrange
        var pcm = new byte[3200];

        // Act
        var level = AudioLevelMeter.Measure(pcm);

        // Assert
        Assert.Equal(AudioLevelMeter.SilenceDbfs, level.PeakDbfs);
        Assert.Equal(AudioLevelMeter.SilenceDbfs, level.RmsDbfs);
    }

    [Fact]
    public void Measure_FullScaleSquareWave_ReturnsZeroDbfs()
    {
        // Arrange
        var pcm = Pcm16([short.MaxValue, short.MinValue, short.MaxValue, short.MinValue]);

        // Act
        var level = AudioLevelMeter.Measure(pcm);

        // Assert
        Assert.Equal(0, level.PeakDbfs, precision: 1);
        Assert.Equal(0, level.RmsDbfs, precision: 1);
    }

    [Fact]
    public void Measure_HalfScaleSignal_ReturnsAboutMinusSixDbfs()
    {
        // Arrange
        var pcm = Pcm16([16384, -16384, 16384, -16384]);

        // Act
        var level = AudioLevelMeter.Measure(pcm);

        // Assert
        Assert.Equal(-6.0, level.PeakDbfs, precision: 1);
    }

    private static byte[] Pcm16(short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return bytes;
    }
}
