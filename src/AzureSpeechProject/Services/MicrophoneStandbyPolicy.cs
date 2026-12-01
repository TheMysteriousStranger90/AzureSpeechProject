using AzureSpeechProject.Models;

namespace AzureSpeechProject.Services;

/// <summary>Pure rules behind "Keep microphone ready": Bluetooth detection and the per-mode decision.</summary>
internal static class MicrophoneStandbyPolicy
{
    /// <summary>
    /// Windows enumerates Bluetooth audio under bus enumerators starting with "BTH": BTHENUM (classic),
    /// BTHHFENUM (Hands-Free headset microphones) and BTHLEDEVICE / BTHLE (LE Audio).
    /// </summary>
    public static bool IsBluetoothEnumerator(string? enumeratorName) =>
        !string.IsNullOrEmpty(enumeratorName) && enumeratorName.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);

    public static bool ShouldKeepReady(MicrophoneStandbyMode mode, bool isBluetooth) => mode switch
    {
        MicrophoneStandbyMode.Always => true,
        MicrophoneStandbyMode.Never => false,
        _ => isBluetooth
    };

    /// <summary>
    /// Finds the Core Audio endpoint for a WinMM device name. WinMM truncates names to 31 characters, so the Core
    /// Audio friendly name must start with it. Returns -1 when no endpoint matches.
    /// </summary>
    public static int FindEndpoint(string winMmDeviceName, IReadOnlyList<string> endpointFriendlyNames)
    {
        ArgumentNullException.ThrowIfNull(endpointFriendlyNames);

        if (string.IsNullOrEmpty(winMmDeviceName))
        {
            return -1;
        }

        for (var i = 0; i < endpointFriendlyNames.Count; i++)
        {
            if (endpointFriendlyNames[i].StartsWith(winMmDeviceName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}
