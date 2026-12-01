namespace AzureSpeechProject.Interfaces;

internal interface IMicrophoneStandby
{
    /// <summary>
    /// Opens or closes the microphone outside recordings according to the "Keep microphone ready" setting.
    /// Best effort: failures are logged, never thrown, because standby only speeds up the next recording.
    /// </summary>
    Task ApplyStandbyAsync(CancellationToken cancellationToken = default);
}
