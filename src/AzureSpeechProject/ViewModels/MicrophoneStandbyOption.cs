using AzureSpeechProject.Models;

namespace AzureSpeechProject.ViewModels;

/// <summary>One entry of the "Keep microphone ready" combo box; the combo box shows <see cref="Label"/>.</summary>
internal sealed record MicrophoneStandbyOption(MicrophoneStandbyMode Mode, string Label)
{
    public static IReadOnlyList<MicrophoneStandbyOption> All { get; } =
    [
        new(MicrophoneStandbyMode.Automatic, "Automatic (Bluetooth microphones)"),
        new(MicrophoneStandbyMode.Always, "Always"),
        new(MicrophoneStandbyMode.Never, "Never")
    ];

    public static MicrophoneStandbyOption For(MicrophoneStandbyMode mode) =>
        All.FirstOrDefault(option => option.Mode == mode) ?? All[0];

    public override string ToString() => Label;
}
