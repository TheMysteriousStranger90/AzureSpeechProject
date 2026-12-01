namespace AzureSpeechProject.Services;

/// <summary>
/// Decides when a capture device is really streaming. Some wireless headsets deliver one buffer seconds after being
/// opened and then only a trickle until the audio link is up, so "first audio arrived" is not "ready". The stream is
/// ready once the last second of wall-clock time delivered at least 80% of real-time audio.
/// Not thread-safe: call from the single NAudio callback thread.
/// </summary>
internal sealed class StreamReadinessDetector(TimeProvider timeProvider, int bytesPerSecond)
{
    private const double MinimumRealTimeRatio = 0.8;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    private readonly Queue<(long Timestamp, int Bytes)> _chunks = new();
    private long _firstTimestamp;
    private long _bytesInWindow;
    private bool _hasData;

    public bool IsReady { get; private set; }

    /// <summary>Records a delivered buffer and returns whether the stream is ready.</summary>
    public bool OnData(int bytes)
    {
        if (IsReady)
        {
            return true;
        }

        var now = timeProvider.GetTimestamp();
        if (!_hasData)
        {
            _hasData = true;
            _firstTimestamp = now;
        }

        _chunks.Enqueue((now, bytes));
        _bytesInWindow += bytes;

        while (_chunks.Count > 0 && timeProvider.GetElapsedTime(_chunks.Peek().Timestamp, now) > Window)
        {
            _bytesInWindow -= _chunks.Dequeue().Bytes;
        }

        var observedLongEnough = timeProvider.GetElapsedTime(_firstTimestamp, now) >= Window;
        IsReady = observedLongEnough && _bytesInWindow >= bytesPerSecond * Window.TotalSeconds * MinimumRealTimeRatio;
        return IsReady;
    }
}
