using System.Runtime.InteropServices;
using Microsoft.CognitiveServices.Speech.Audio;

namespace AzureSpeechProject.Extensions;

internal static class PushAudioInputStreamExtensions
{
    /// <summary>
    /// Writes <paramref name="data"/> without an extra copy when it wraps a whole array from index 0 (the capture
    /// service always produces that); otherwise falls back to copying, because the SDK only accepts arrays.
    /// </summary>
    public static void Write(this PushAudioInputStream stream, ReadOnlyMemory<byte> data)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (MemoryMarshal.TryGetArray(data, out var segment) && segment.Array is not null && segment.Offset == 0)
        {
            stream.Write(segment.Array, segment.Count);
            return;
        }

        stream.Write(data.ToArray());
    }
}
