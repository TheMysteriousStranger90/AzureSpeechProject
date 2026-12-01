namespace AzureSpeechProject.Models;

internal sealed record AppSettings
{
    public string Region { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string SpeechLanguage { get; set; } = "en-US";
    public int SampleRate { get; set; } = 16000;
    public int BitsPerSample { get; set; } = 16;
    public int Channels { get; set; } = 1;
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>WinMM capture device name; empty means the Windows default input device.</summary>
    public string MicrophoneDeviceName { get; set; } = string.Empty;

    /// <summary>
    /// Whether the microphone stays open between recordings so wireless headsets are already streaming when recording
    /// starts. Automatic keeps Bluetooth microphones ready. Audio outside a recording is discarded immediately.
    /// </summary>
    public MicrophoneStandbyMode MicrophoneStandby { get; set; } = MicrophoneStandbyMode.Automatic;
}
