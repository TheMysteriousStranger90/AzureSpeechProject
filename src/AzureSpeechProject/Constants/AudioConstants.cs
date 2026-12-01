namespace AzureSpeechProject.Constants;

internal static class AudioConstants
{
    public const int BufferMilliseconds = 50;
    public const int StopDelayMilliseconds = 500;
    public const int DefaultSampleRate = 16000;
    public const int DefaultBitsPerSample = 16;
    public const int DefaultChannels = 1;

    // The Speech SDK push stream accepts only 16-bit signed PCM, mono, at 8 kHz or 16 kHz
    // (https://learn.microsoft.com/azure/ai-services/speech-service/how-to-use-audio-input-streams).
    public static readonly IReadOnlyList<int> SupportedSampleRates = [8000, 16000];
    public static readonly IReadOnlyList<int> SupportedBitsPerSample = [16];
    public static readonly IReadOnlyList<int> SupportedChannels = [1];
}
