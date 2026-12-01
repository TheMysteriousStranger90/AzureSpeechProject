namespace AzureSpeechProject.Constants;

/// <summary>
/// Where the app keeps its files. <see cref="AppDataFolder"/> and <see cref="DefaultOutputDirectory"/> keep their
/// historical names on purpose: renaming them would orphan existing users' encrypted settings and transcripts.
/// </summary>
internal static class PathConstants
{
    /// <summary>Roaming per-user folder holding <c>settings.json</c> (Azure key encrypted with DPAPI).</summary>
    public static readonly string AppDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AzureSpeechProject");

    /// <summary>Per-user, per-machine log folder; always writable, unlike the install or working directory.</summary>
    public static readonly string LocalLogsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AzioSpeech",
        "Logs");

    /// <summary>Transcript folder used until the user picks another one in Settings.</summary>
    public static readonly string DefaultOutputDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "AzioSpeechRecognitionAndTranslation",
        "Transcripts");
}
