namespace AzureSpeechProject.Interfaces;

internal interface IAudioInputDeviceService
{
    /// <summary>Names of the connected capture devices; the index is the WinMM device number.</summary>
    IReadOnlyList<string> GetInputDeviceNames();
}
