using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Platform.Storage;
using AzureSpeechProject.Constants;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using AzureSpeechProject.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace AzureSpeechProject.ViewModels;

internal sealed partial class SettingsViewModel : ReactiveObject, IActivatableViewModel, IDisposable
{
    private readonly ILogger _logger;
    private readonly ISettingsService _settingsService;
    private readonly IAudioInputDeviceService _inputDevices;
    private readonly IMicrophoneStandby _microphoneStandby;
    private CancellationTokenSource? _operationCts;
    private bool _disposed;
    private bool _isLoadingSettings;

    private static readonly TimeSpan CredentialsCheckDelay = TimeSpan.FromMilliseconds(300);

    public ViewModelActivator Activator { get; } = new();

    [Reactive] public partial string Region { get; set; } = string.Empty;
    [Reactive] public partial string Key { get; set; } = string.Empty;
    [Reactive] public partial bool ShowKey { get; set; }

    [Reactive] public partial string SelectedSpeechLanguage { get; set; } = SupportedLanguages.SpeechRecognitionLanguages[0];

    public IReadOnlyList<string> AvailableSpeechLanguages { get; } = SupportedLanguages.SpeechRecognitionLanguages;

    [Reactive] public partial int SelectedSampleRate { get; set; } = AudioConstants.DefaultSampleRate;
    public IReadOnlyList<int> SampleRates { get; } = AudioConstants.SupportedSampleRates;

    [Reactive] public partial int SelectedBitsPerSample { get; set; } = AudioConstants.DefaultBitsPerSample;
    public IReadOnlyList<int> BitsPerSample { get; } = AudioConstants.SupportedBitsPerSample;

    [Reactive] public partial int SelectedChannels { get; set; } = AudioConstants.DefaultChannels;
    public IReadOnlyList<int> Channels { get; } = AudioConstants.SupportedChannels;

    /// <summary>First entry of <see cref="AvailableMicrophones"/>; saved as an empty device name.</summary>
    public const string SystemDefaultMicrophone = "Windows default input device";

    [Reactive] public partial IReadOnlyList<string> AvailableMicrophones { get; private set; } = [SystemDefaultMicrophone];
    [Reactive] public partial string SelectedMicrophone { get; set; } = SystemDefaultMicrophone;

    /// <summary>"Keep microphone ready" modes: Automatic (Bluetooth microphones), Always, Never.</summary>
    public IReadOnlyList<MicrophoneStandbyOption> MicrophoneStandbyOptions { get; } = MicrophoneStandbyOption.All;

    [Reactive]
    public partial MicrophoneStandbyOption SelectedMicrophoneStandby { get; set; } =
        MicrophoneStandbyOption.For(MicrophoneStandbyMode.Automatic);

    /// <summary>What the selected mode means for the selected microphone (e.g. Bluetooth, kept ready).</summary>
    [Reactive] public partial string MicrophoneStandbyInfo { get; private set; } = string.Empty;

    [Reactive] public partial string OutputDirectory { get; set; } = string.Empty;

    [Reactive] public partial bool AreCredentialsSaved { get; private set; }

    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleShowKeyCommand { get; }

    public SettingsViewModel(
        ILogger logger,
        ISettingsService settingsService,
        IAudioInputDeviceService inputDevices,
        IMicrophoneStandby microphoneStandby)
    {
        _logger = logger;
        _settingsService = settingsService;
        _inputDevices = inputDevices;
        _microphoneStandby = microphoneStandby;

        SaveCommand = ReactiveCommand.CreateFromTask(SaveSettingsAsync);
        ResetCommand = ReactiveCommand.CreateFromTask(ResetSettingsAsync);
        BrowseCommand = ReactiveCommand.CreateFromTask(BrowseForDirectory);
        ToggleShowKeyCommand = ReactiveCommand.Create(() =>
        {
            ShowKey = !ShowKey;
            return Unit.Default;
        });

        if (string.IsNullOrWhiteSpace(OutputDirectory))
        {
            OutputDirectory = PathConstants.DefaultOutputDirectory;
        }

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(x => x.SelectedMicrophone, x => x.SelectedMicrophoneStandby)
                .Subscribe(_ => UpdateMicrophoneStandbyInfo())
                .DisposeWith(disposables);

            _operationCts = new CancellationTokenSource();

            Observable.FromAsync(() => LoadSettingsAsync(_operationCts.Token))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(
                    _ => { _logger.Log("Settings loaded on activation"); },
                    ex => _logger.Log($"Error loading settings on activation: {ex.Message}"))
                .DisposeWith(disposables);

            // One subscription for the view's lifetime: wait until typing pauses, then compare with the saved
            // (cached) settings. Switch drops a comparison that is still running when the user types again.
            Observable.CombineLatest(
                    this.WhenAnyValue(x => x.Region),
                    this.WhenAnyValue(x => x.Key),
                    (region, key) => (Region: region, Key: key))
                .Skip(1)
                .Where(_ => !_isLoadingSettings)
                .Throttle(CredentialsCheckDelay, RxSchedulers.TaskpoolScheduler)
                .Select(credentials => Observable.FromAsync(ct => AreCredentialsSavedAsync(credentials.Region, credentials.Key, ct)))
                .Switch()
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(
                    saved =>
                    {
                        AreCredentialsSaved = saved;
                        _logger.Log(LogLevel.Debug, $"Settings changed - AreCredentialsSaved: {saved}");
                    },
                    ex => _logger.Log(LogLevel.Warning, $"Error checking saved credentials: {ex.Message}"))
                .DisposeWith(disposables);

            Disposable.Create(() =>
            {
                _operationCts?.Cancel();
                _operationCts?.Dispose();
                _operationCts = null;
            }).DisposeWith(disposables);
        });
    }

    /// <summary>
    /// Re-reads connected microphones every time settings load (each time the tab opens), so a headset plugged in
    /// later shows up. A saved device that is currently unplugged stays in the list so the choice is not lost.
    /// </summary>
    private void LoadMicrophones(string savedDeviceName)
    {
        IReadOnlyList<string> connected = _inputDevices.GetInputDeviceNames();
        var hasSavedDevice = !string.IsNullOrWhiteSpace(savedDeviceName);
        var savedIsMissing = hasSavedDevice && !connected.Contains(savedDeviceName, StringComparer.Ordinal);

        AvailableMicrophones = savedIsMissing
            ? [SystemDefaultMicrophone, .. connected, savedDeviceName]
            : [SystemDefaultMicrophone, .. connected];
        SelectedMicrophone = hasSavedDevice ? savedDeviceName : SystemDefaultMicrophone;

        _logger.Log(LogLevel.Debug, $"Microphones found: {connected.Count}, selected: '{SelectedMicrophone}'");
    }

    private void UpdateMicrophoneStandbyInfo()
    {
        var preferredName = SelectedMicrophone == SystemDefaultMicrophone ? string.Empty : SelectedMicrophone;
        var deviceNumber = MicrophoneSelector.Resolve(preferredName, _inputDevices.GetInputDeviceNames());
        var isBluetooth = _inputDevices.IsBluetooth(deviceNumber);
        var connection = isBluetooth ? "connected via Bluetooth" : "not a Bluetooth device";

        MicrophoneStandbyInfo = SelectedMicrophoneStandby.Mode switch
        {
            MicrophoneStandbyMode.Automatic when isBluetooth =>
                $"This microphone is {connection}, so it is kept ready between recordings.",
            MicrophoneStandbyMode.Automatic =>
                $"This microphone is {connection}, so it is opened only while recording.",
            MicrophoneStandbyMode.Always => "The microphone is kept ready between recordings.",
            _ => "The microphone is opened only while recording."
        };
    }

    private async Task<bool> AreCredentialsSavedAsync(string region, string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var saved = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        return saved.Region == region && saved.Key == key;
    }

    public async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        _isLoadingSettings = true;

        try
        {
            var settings = await _settingsService.LoadSettingsAsync(cancellationToken);

            _logger.Log(LogLevel.Debug, $"Loaded from service - OutputDirectory: '{settings.OutputDirectory}'");

            Region = settings.Region ?? string.Empty;
            Key = settings.Key ?? string.Empty;
            SelectedSpeechLanguage = settings.SpeechLanguage ?? SupportedLanguages.SpeechRecognitionLanguages[0];
            SelectedSampleRate = settings.SampleRate;
            SelectedBitsPerSample = settings.BitsPerSample;
            SelectedChannels = settings.Channels;
            LoadMicrophones(settings.MicrophoneDeviceName);
            SelectedMicrophoneStandby = MicrophoneStandbyOption.For(settings.MicrophoneStandby);

            if (!string.IsNullOrWhiteSpace(settings.OutputDirectory))
            {
                OutputDirectory = settings.OutputDirectory;
            }
            else
            {
                OutputDirectory = PathConstants.DefaultOutputDirectory;
            }

            var hasCredentials = !string.IsNullOrWhiteSpace(Region) && !string.IsNullOrWhiteSpace(Key);
            AreCredentialsSaved = hasCredentials;
            _logger.Log(LogLevel.Debug, $"Credentials loaded - AreCredentialsSaved: {AreCredentialsSaved}");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Settings loading was cancelled");
            throw;
        }
        catch (IOException ex)
        {
            _logger.Log($"Error loading settings in ViewModel: {ex.Message}");

            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                OutputDirectory = PathConstants.DefaultOutputDirectory;
            }

            throw;
        }
        catch (System.Text.Json.JsonException ex)
        {
            _logger.Log($"JSON error loading settings: {ex.Message}");

            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                OutputDirectory = PathConstants.DefaultOutputDirectory;
            }

            throw;
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private async Task SaveSettingsAsync()
    {
        using var saveCts = new CancellationTokenSource(TimeoutConstants.OperationTimeout);

        try
        {
            _logger.Log(
                $"Saving - Region: {Region}, OutputDirectory: {OutputDirectory}, SpeechLanguage: {SelectedSpeechLanguage}");

            var settings = new AppSettings
            {
                Region = Region,
                Key = Key,
                SpeechLanguage = SelectedSpeechLanguage,
                SampleRate = SelectedSampleRate,
                BitsPerSample = SelectedBitsPerSample,
                Channels = SelectedChannels,
                OutputDirectory = OutputDirectory,
                MicrophoneDeviceName = SelectedMicrophone == SystemDefaultMicrophone ? string.Empty : SelectedMicrophone,
                MicrophoneStandby = SelectedMicrophoneStandby.Mode
            };

            await _settingsService.SaveSettingsAsync(settings, saveCts.Token);

            // Open or close the microphone right away to match the new microphone / "keep ready" choice.
            await _microphoneStandby.ApplyStandbyAsync(saveCts.Token);

            var hasCredentials = !string.IsNullOrWhiteSpace(Region) && !string.IsNullOrWhiteSpace(Key);
            AreCredentialsSaved = hasCredentials;

            _logger.Log($"Settings saved - AreCredentialsSaved: {AreCredentialsSaved}");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Settings save was cancelled or timed out");
            throw;
        }
        catch (IOException ex)
        {
            _logger.Log($"Error saving settings from ViewModel: {ex.Message}");
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log($"Access denied saving settings: {ex.Message}");
            throw;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Invalid operation saving settings: {ex.Message}");
            throw;
        }
    }

    private async Task ResetSettingsAsync()
    {
        using var resetCts = new CancellationTokenSource(TimeoutConstants.OperationTimeout);

        try
        {
            await _settingsService.ResetToDefaultsAsync(resetCts.Token);
            await LoadSettingsAsync(resetCts.Token);
            await _microphoneStandby.ApplyStandbyAsync(resetCts.Token);
            _logger.Log("Settings reset from ViewModel");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Settings reset was cancelled or timed out");
            throw;
        }
        catch (IOException ex)
        {
            _logger.Log($"Error resetting settings from ViewModel: {ex.Message}");
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log($"Access denied resetting settings: {ex.Message}");
            throw;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Invalid operation resetting settings: {ex.Message}");
            throw;
        }
    }

    private async Task BrowseForDirectory()
    {
        try
        {
            var mainWindow = App.Current?.ApplicationLifetime as
                Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;

            if (mainWindow?.MainWindow != null)
            {
                string initialDirectory = string.IsNullOrWhiteSpace(OutputDirectory)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                    : OutputDirectory;

                if (!Directory.Exists(initialDirectory))
                {
                    initialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                }

                var options = new FolderPickerOpenOptions
                {
                    Title = "Select Output Directory",
                    SuggestedStartLocation = await mainWindow.MainWindow.StorageProvider
                        .TryGetFolderFromPathAsync(initialDirectory)
                };

                var result = await mainWindow.MainWindow.StorageProvider.OpenFolderPickerAsync(options);

                if (result.Count > 0)
                {
                    var selectedFolder = result[0];
                    var newPath = selectedFolder.Path.LocalPath;

                    _logger.Log($"User selected new directory: {newPath}");

                    if (OutputDirectory != newPath)
                    {
                        OutputDirectory = newPath;
                        await SaveSettingsAsync();
                        _logger.Log("Settings automatically saved after directory selection");
                    }
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Error browsing for directory: {ex.Message}");

            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                OutputDirectory = PathConstants.DefaultOutputDirectory;
            }

            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log($"Access denied browsing for directory: {ex.Message}");
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = null;

        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
