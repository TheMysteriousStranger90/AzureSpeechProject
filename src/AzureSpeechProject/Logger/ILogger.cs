namespace AzureSpeechProject.Logger;

internal interface ILogger
{
    void Log(LogLevel level, string message);

    /// <summary>Logs at <see cref="LogLevel.Info"/>.</summary>
    void Log(string message) => Log(LogLevel.Info, message);
}
