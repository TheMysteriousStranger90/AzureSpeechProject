namespace AzureSpeechProject.Logger;

internal readonly record struct LogEntry(DateTimeOffset Timestamp, LogLevel Level, string Message);
