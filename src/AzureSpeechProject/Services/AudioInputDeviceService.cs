using System.Runtime.InteropServices;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AzureSpeechProject.Services;

/// <summary>
/// Enumerates WinMM capture devices. WinMM truncates product names to 31 characters, so names may be shortened
/// (for example "Microphone Array (Realtek(R) Au"); they are stored and compared exactly as WinMM reports them.
/// The connection bus (Bluetooth or not) comes from the matching Core Audio endpoint.
/// </summary>
internal sealed class AudioInputDeviceService(ILogger logger) : IAudioInputDeviceService
{
    /// <summary>PKEY_Device_EnumeratorName: the bus enumerator of the device ("BTHHFENUM", "USB", "HDAUDIO"...).</summary>
    private static readonly PropertyKey DeviceEnumeratorName =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    public IReadOnlyList<string> GetInputDeviceNames()
    {
        var count = WaveInEvent.DeviceCount;
        var names = new string[count];
        for (var deviceNumber = 0; deviceNumber < count; deviceNumber++)
        {
            names[deviceNumber] = WaveInEvent.GetCapabilities(deviceNumber).ProductName;
        }

        return names;
    }

    public bool IsBluetooth(int deviceNumber)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();

            if (deviceNumber == MicrophoneSelector.SystemDefaultDeviceNumber)
            {
                if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
                {
                    return false;
                }

                using var defaultEndpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return IsBluetooth(defaultEndpoint);
            }

            var names = GetInputDeviceNames();
            if (deviceNumber < 0 || deviceNumber >= names.Count)
            {
                return false;
            }

            var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
            try
            {
                var index = MicrophoneStandbyPolicy.FindEndpoint(names[deviceNumber], [.. endpoints.Select(e => e.FriendlyName)]);
                return index >= 0 && IsBluetooth(endpoints[index]);
            }
            finally
            {
                endpoints.ForEach(endpoint => endpoint.Dispose());
            }
        }
        catch (COMException ex)
        {
            logger.Log(LogLevel.Warning, $"Could not determine the microphone connection type: {ex.Message}");
            return false;
        }
    }

    private static bool IsBluetooth(MMDevice endpoint) =>
        endpoint.Properties.Contains(DeviceEnumeratorName) &&
        MicrophoneStandbyPolicy.IsBluetoothEnumerator(endpoint.Properties[DeviceEnumeratorName].Value as string);
}
