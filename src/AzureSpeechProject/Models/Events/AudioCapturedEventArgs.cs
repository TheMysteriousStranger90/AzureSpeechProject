namespace AzureSpeechProject.Models.Events;

/// <summary>
/// One captured PCM chunk. The buffer is a private copy made once by the capture service and never modified,
/// so every subscriber can read it without copying again.
/// </summary>
internal sealed class AudioCapturedEventArgs(ReadOnlyMemory<byte> audioData) : EventArgs
{
    public ReadOnlyMemory<byte> AudioData { get; } = audioData;

    public int Length => AudioData.Length;
}
