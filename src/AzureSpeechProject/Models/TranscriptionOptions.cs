namespace AzureSpeechProject.Models;

internal sealed class TranscriptionOptions
{
    public bool DetectSpeakers { get; set; }
    public string Language { get; set; } = "en-US";
    public bool EnableProfanityFilter { get; set; } = true;
    public bool EnableWordLevelTimestamps { get; set; } = true;
}
