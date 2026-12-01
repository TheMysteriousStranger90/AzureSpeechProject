namespace AzureSpeechProject.Models;

internal sealed class TranslationResult
{
    public string TranslatedText { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public TimeSpan Duration { get; set; }
}
