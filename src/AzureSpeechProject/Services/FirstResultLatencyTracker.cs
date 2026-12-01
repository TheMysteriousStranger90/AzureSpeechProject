using System.Globalization;
using AzureSpeechProject.Logger;

namespace AzureSpeechProject.Services;

/// <summary>
/// Logs, once per recording session, how long the Speech service took to return the first live (interim) text and
/// the first final phrase. Only timings are logged, never text. Thread-safe: SDK events arrive on SDK threads.
/// </summary>
internal sealed class FirstResultLatencyTracker(ILogger logger, TimeProvider timeProvider, string source)
{
    private long _startTimestamp;
    private int _interimLogged;
    private int _finalLogged;

    public void Start()
    {
        Interlocked.Exchange(ref _startTimestamp, timeProvider.GetTimestamp());
        Interlocked.Exchange(ref _interimLogged, 0);
        Interlocked.Exchange(ref _finalLogged, 0);
    }

    public void OnInterim()
    {
        if (Interlocked.Exchange(ref _interimLogged, 1) == 0)
        {
            LogElapsed("live text");
        }
    }

    public void OnFinal()
    {
        if (Interlocked.Exchange(ref _finalLogged, 1) == 0)
        {
            LogElapsed("final phrase");
        }
    }

    private void LogElapsed(string what)
    {
        var elapsed = timeProvider.GetElapsedTime(Interlocked.Read(ref _startTimestamp));
        logger.Log(string.Create(CultureInfo.InvariantCulture,
            $"⏱️ {source}: first {what} after {elapsed.TotalSeconds:F1} s"));
    }
}
