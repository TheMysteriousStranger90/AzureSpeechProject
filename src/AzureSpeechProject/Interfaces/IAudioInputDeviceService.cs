namespace AzureSpeechProject.Interfaces;

internal interface IAudioInputDeviceService
{
    /// <summary>Names of the connected capture devices; the index is the WinMM device number.</summary>
    IReadOnlyList<string> GetInputDeviceNames();

    /// <summary>
    /// Whether the WinMM capture device (-1 = Windows default input device) is connected via Bluetooth.
    /// Returns false when it cannot be determined.
    /// </summary>
    bool IsBluetooth(int deviceNumber);
}
