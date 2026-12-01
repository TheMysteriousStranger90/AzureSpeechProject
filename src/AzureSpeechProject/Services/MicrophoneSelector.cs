namespace AzureSpeechProject.Services;

/// <summary>Maps the microphone saved in settings (by name) to a WinMM capture device number.</summary>
internal static class MicrophoneSelector
{
    /// <summary>WAVE_MAPPER: WinMM follows the default input device chosen in Windows sound settings.</summary>
    public const int SystemDefaultDeviceNumber = -1;

    /// <summary>
    /// Device numbers shift when devices are plugged in or out, so settings store the name. An empty preference
    /// or a device that is no longer connected falls back to the Windows default input device.
    /// </summary>
    public static int Resolve(string? preferredDeviceName, IReadOnlyList<string> connectedDeviceNames)
    {
        ArgumentNullException.ThrowIfNull(connectedDeviceNames);

        if (string.IsNullOrWhiteSpace(preferredDeviceName))
        {
            return SystemDefaultDeviceNumber;
        }

        for (var deviceNumber = 0; deviceNumber < connectedDeviceNames.Count; deviceNumber++)
        {
            if (string.Equals(connectedDeviceNames[deviceNumber], preferredDeviceName, StringComparison.Ordinal))
            {
                return deviceNumber;
            }
        }

        return SystemDefaultDeviceNumber;
    }
}
