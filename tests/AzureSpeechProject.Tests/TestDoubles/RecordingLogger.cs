using System.Collections.Concurrent;
using AzureSpeechProject.Logger;

namespace AzureSpeechProject.Tests.TestDoubles;

/// <summary>In-memory <see cref="ILogger"/> that keeps every message so tests can assert on what was logged.</summary>
internal sealed class RecordingLogger : ILogger
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => [.. _messages];

    public void Log(LogLevel level, string message) => _messages.Enqueue(message);
}
