namespace AzureSpeechProject.Models;

/// <summary>Whether the microphone stays open between recordings ("Keep microphone ready").</summary>
internal enum MicrophoneStandbyMode
{
    /// <summary>Keep ready only for Bluetooth microphones, which need seconds to start streaming.</summary>
    Automatic,

    /// <summary>Always keep the microphone open while the app runs.</summary>
    Always,

    /// <summary>Open the microphone only while recording.</summary>
    Never
}
