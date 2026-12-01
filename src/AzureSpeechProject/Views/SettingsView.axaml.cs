using ReactiveUI.Avalonia;
using AzureSpeechProject.ViewModels;

namespace AzureSpeechProject.Views;

internal sealed partial class SettingsView : ReactiveUserControl<SettingsViewModel>
{
    public SettingsView()
    {
        InitializeComponent();
    }
}
