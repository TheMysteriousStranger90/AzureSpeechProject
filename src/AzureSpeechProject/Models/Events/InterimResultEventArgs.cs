namespace AzureSpeechProject.Models.Events;

/// <summary>
/// The Speech service's current hypothesis for the phrase being spoken. It is replaced by newer hypotheses and
/// finally by the recognized phrase, so it is shown live but never saved.
/// </summary>
internal sealed class InterimResultEventArgs(string text) : EventArgs
{
    public string Text { get; } = text;
}
