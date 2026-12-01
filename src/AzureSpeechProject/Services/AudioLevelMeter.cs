using System.Buffers.Binary;

namespace AzureSpeechProject.Services;

/// <summary>Peak and RMS level of 16-bit little-endian PCM, in dBFS (0 = full scale).</summary>
internal static class AudioLevelMeter
{
    /// <summary>Reported for digital silence instead of negative infinity.</summary>
    public const double SilenceDbfs = -96.0;

    public static AudioLevel Measure(ReadOnlySpan<byte> pcm16)
    {
        var sampleCount = pcm16.Length / 2;
        if (sampleCount == 0)
        {
            return new AudioLevel(SilenceDbfs, SilenceDbfs);
        }

        var peak = 0;
        double sumOfSquares = 0;

        for (var i = 0; i < sampleCount; i++)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(i * 2, 2));
            var magnitude = Math.Abs(sample);
            peak = Math.Max(peak, magnitude);
            sumOfSquares += (double)sample * sample;
        }

        var rms = Math.Sqrt(sumOfSquares / sampleCount);
        return new AudioLevel(ToDbfs(peak), ToDbfs(rms));
    }

    private static double ToDbfs(double amplitude) =>
        amplitude <= 0 ? SilenceDbfs : Math.Max(SilenceDbfs, 20 * Math.Log10(amplitude / short.MaxValue));
}
