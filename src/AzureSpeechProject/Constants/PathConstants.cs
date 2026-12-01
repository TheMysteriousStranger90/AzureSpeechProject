namespace AzureSpeechProject.Constants;

internal static class PathConstants
{
    public static readonly string AppDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AzureSpeechProject");

    /// <summary>Per-user, per-machine log folder; always writable, unlike the install or working directory.</summary>
    public static readonly string LocalLogsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AzioSpeech",
        "Logs");

    public static readonly string DefaultOutputDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "AzioSpeechRecognitionAndTranslation",
        "Transcripts");
}
