using AzureSpeechProject.Interfaces;
using NAudio.Wave;

namespace AzureSpeechProject.Services;

/// <summary>
/// Enumerates WinMM capture devices. WinMM truncates product names to 31 characters, so names may be shortened
/// (for example "Microphone Array (Realtek(R) Au"); they are stored and compared exactly as WinMM reports them.
/// </summary>
internal sealed class AudioInputDeviceService : IAudioInputDeviceService
{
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
}
