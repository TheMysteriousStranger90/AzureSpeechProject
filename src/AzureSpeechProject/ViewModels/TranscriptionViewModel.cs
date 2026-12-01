using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using AzureSpeechProject.Constants;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using AzureSpeechProject.Models.Events;
using AzureSpeechProject.Services;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace AzureSpeechProject.ViewModels;

internal sealed partial class TranscriptionViewModel : ReactiveObject, IActivatableViewModel, IDisposable
{
    private readonly ILogger _logger;
    private readonly TranscriptionService _transcriptionService;
    private readonly TranslationService _translationService;
    private readonly ITranscriptFileService _fileService;
    private readonly AudioCaptureService _audioCaptureService;
    private readonly ISettingsService _settingsService;
    private readonly ObservableAsPropertyHelper<bool> _canSave;
    private readonly ObservableAsPropertyHelper<bool> _canClear;
    private readonly ObservableAsPropertyHelper<bool> _canSelectTargetLanguage;

    // Both documents are only touched on the UI thread: service events are marshalled with ObserveOn.
    private TranscriptionDocument _document = new();
    private TranscriptionDocument _translationDocument = new();
    private CancellationTokenSource? _recordingCts;
    private bool _isStopping;
    private bool _disposed;

    [Reactive] public partial string CurrentTranscript { get; private set; } = string.Empty;
    [Reactive] public partial string CurrentTranslation { get; private set; } = string.Empty;

    /// <summary>Live hypothesis for the phrase being spoken; cleared when the final phrase arrives. Never saved.</summary>
    [Reactive] public partial string PartialTranscript { get; private set; } = string.Empty;

    /// <summary>Live translation of the phrase being spoken; cleared when the final translation arrives. Never saved.</summary>
    [Reactive] public partial string PartialTranslation { get; private set; } = string.Empty;
    [Reactive] public partial bool IsRecording { get; set; }

    /// <summary>
    /// True once the microphone has delivered its first audio. Wireless headsets stay silent for a few seconds after
    /// Start; speech in that window is lost, so the recording overlay tells the user to wait until this turns true.
    /// </summary>
    [Reactive] public partial bool IsMicrophoneReady { get; private set; }

    /// <summary>Large prompt shown in the recording overlay ("Preparing microphone..." / "Listening - speak now").</summary>
    [Reactive] public partial string RecordingHint { get; private set; } = string.Empty;
    [Reactive] public partial bool EnableTranslation { get; set; }
    [Reactive] public partial bool IncludeTimestamps { get; set; } = true;
    [Reactive] public partial bool DetectSpeakers { get; set; }
    [Reactive] public partial string SelectedTargetLanguage { get; set; } = string.Empty;
    [Reactive] public partial string TranslationHeader { get; set; } = "Translation";
    [Reactive] public partial string Status { get; set; } = "Ready to record";
    [Reactive] public partial TranscriptFormat SelectedOutputFormat { get; set; } = TranscriptFormat.Text;

    public IReadOnlyList<string> AvailableLanguages { get; } = SupportedLanguages.TranslationLanguages;

    public IReadOnlyList<TranscriptFormat> OutputFormats { get; } =
        [TranscriptFormat.Text, TranscriptFormat.Json, TranscriptFormat.Srt];

    public ReactiveCommand<Unit, Unit> StartCommand { get; }
    public ReactiveCommand<Unit, Unit> StopCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    public bool CanSave => _canSave.Value;
    public bool CanClear => _canClear.Value;

    /// <summary>The target language can change only while translation is enabled and nothing is recording.</summary>
    public bool CanSelectTargetLanguage => _canSelectTargetLanguage.Value;

    public TranscriptionViewModel(
        ILogger logger,
        TranscriptionService transcriptionService,
        TranslationService translationService,
        ITranscriptFileService fileService,
        AudioCaptureService audioCaptureService,
        ISettingsService settingsService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _transcriptionService = transcriptionService ?? throw new ArgumentNullException(nameof(transcriptionService));
        _translationService = translationService ?? throw new ArgumentNullException(nameof(translationService));
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _audioCaptureService = audioCaptureService ?? throw new ArgumentNullException(nameof(audioCaptureService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));

        var canStart = this.WhenAnyValue(x => x.IsRecording, isRecording => !isRecording);
        StartCommand = ReactiveCommand.CreateFromTask(StartRecordingAsync, canStart);

        var canStop = this.WhenAnyValue(x => x.IsRecording);
        StopCommand = ReactiveCommand.CreateFromTask(StopRecordingAsync, canStop);

        var canSaveOrClear = this.WhenAnyValue(x => x.CurrentTranscript, x => x.IsRecording,
            (transcript, recording) => !string.IsNullOrWhiteSpace(transcript) && !recording);
        _canSave = canSaveOrClear.ToProperty(this, x => x.CanSave);
        SaveCommand = ReactiveCommand.CreateFromTask(SaveTranscriptAsync, canSaveOrClear);
        _canClear = canSaveOrClear.ToProperty(this, x => x.CanClear);
        ClearCommand = ReactiveCommand.Create(ClearTranscript, canSaveOrClear);

        _canSelectTargetLanguage = this
            .WhenAnyValue(x => x.EnableTranslation, x => x.IsRecording, (enabled, recording) => enabled && !recording)
            .ToProperty(this, x => x.CanSelectTargetLanguage);

        this.WhenAnyValue(x => x.EnableTranslation)
            .Subscribe(enabled =>
            {
                if (enabled && string.IsNullOrEmpty(SelectedTargetLanguage))
                {
                    SelectedTargetLanguage = "it";
                }
            });

        this.WhenAnyValue(x => x.SelectedTargetLanguage, x => x.EnableTranslation)
            .Subscribe(tuple =>
            {
                var (lang, enabled) = tuple;
                TranslationHeader = enabled
                    ? $"Translation ({SupportedLanguages.LanguageNames.GetValueOrDefault(lang, lang)})"
                    : "Translation (Disabled)";
            });

        // Both panes are rebuilt from the stored segments, so the toggle is safe even while recording.
        this.WhenAnyValue(x => x.IncludeTimestamps)
            .Skip(1)
            .Subscribe(_ => RefreshDisplay());

        this.WhenActivated(disposables =>
        {
            StartCommand.ThrownExceptions
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(ex =>
                {
                    _logger.Log($"❌ Error in StartCommand: {ex.Message}");
                    HandleRecordingError(ex);
                })
                .DisposeWith(disposables);

            StopCommand.ThrownExceptions
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(ex =>
                {
                    _logger.Log($"❌ Error in StopCommand: {ex.Message}");
                    Status = $"Error stopping: {ex.Message}";
                    IsRecording = false;
                })
                .DisposeWith(disposables);

            SaveCommand.ThrownExceptions
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(ex =>
                {
                    _logger.Log($"❌ Error in SaveCommand: {ex.Message}");
                    Status = $"Error saving: {ex.Message}";
                })
                .DisposeWith(disposables);

            Observable.FromEventPattern<EventHandler<TranscriptionSegmentEventArgs>, TranscriptionSegmentEventArgs>(
                    h => _transcriptionService.OnTranscriptionUpdated += h,
                    h => _transcriptionService.OnTranscriptionUpdated -= h)
                .Select(e => e.EventArgs)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(HandleTranscriptionUpdated,
                    ex => _logger.Log($"Error in transcription subscription: {ex.Message}"))
                .DisposeWith(disposables);

            Observable.FromEventPattern<EventHandler<TranslationResultEventArgs>, TranslationResultEventArgs>(
                    h => _translationService.OnTranslationUpdated += h,
                    h => _translationService.OnTranslationUpdated -= h)
                .Select(e => e.EventArgs)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(HandleTranslationUpdated,
                    ex => _logger.Log($"Error in translation subscription: {ex.Message}"))
                .DisposeWith(disposables);

            Observable.FromEventPattern<EventHandler<InterimResultEventArgs>, InterimResultEventArgs>(
                    h => _transcriptionService.InterimResultUpdated += h,
                    h => _transcriptionService.InterimResultUpdated -= h)
                .Select(e => e.EventArgs.Text)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Where(_ => IsRecording)
                .Subscribe(text => PartialTranscript = text,
                    ex => _logger.Log($"Error in interim transcription subscription: {ex.Message}"))
                .DisposeWith(disposables);

            Observable.FromEventPattern<EventHandler<InterimResultEventArgs>, InterimResultEventArgs>(
                    h => _translationService.InterimResultUpdated += h,
                    h => _translationService.InterimResultUpdated -= h)
                .Select(e => e.EventArgs.Text)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Where(_ => IsRecording)
                .Subscribe(text => PartialTranslation = text,
                    ex => _logger.Log($"Error in interim translation subscription: {ex.Message}"))
                .DisposeWith(disposables);

            Observable.Merge(
                    Observable.FromEventPattern<EventHandler<RecognitionFailedEventArgs>, RecognitionFailedEventArgs>(
                        h => _transcriptionService.RecognitionFailed += h,
                        h => _transcriptionService.RecognitionFailed -= h),
                    Observable.FromEventPattern<EventHandler<RecognitionFailedEventArgs>, RecognitionFailedEventArgs>(
                        h => _translationService.RecognitionFailed += h,
                        h => _translationService.RecognitionFailed -= h))
                .Select(e => e.EventArgs)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .SelectMany(e => Observable.FromAsync(() => HandleRecognitionFailedAsync(e)))
                .Subscribe(_ => { }, ex => _logger.Log($"Error in recognition failure subscription: {ex.Message}"))
                .DisposeWith(disposables);

            Disposable.Create(() =>
            {
                _recordingCts?.Cancel();
                _recordingCts?.Dispose();
                _recordingCts = null;
            }).DisposeWith(disposables);
        });
    }

    private void HandleRecordingError(Exception ex)
    {
        IsRecording = false;

        Status = ex switch
        {
            NAudio.MmException =>
                "⚠️ Microphone error - Check if microphone is available and not used by another app",
            UnauthorizedAccessException =>
                "⚠️ Microphone access denied - Enable microphone permissions in Windows Settings",
            InvalidOperationException when ex.Message.Contains("microphone", StringComparison.OrdinalIgnoreCase) =>
                "⚠️ Cannot access microphone - It may be in use by another application",
            System.Net.Http.HttpRequestException => "⚠️ Network error - Check your internet connection",
            TimeoutException => "⚠️ Operation timed out - Please try again",
            OperationCanceledException => "Recording cancelled",
            _ => $"⚠️ Error: {ex.Message}"
        };
    }

    private async Task HandleRecognitionFailedAsync(RecognitionFailedEventArgs e)
    {
        _logger.Log($"❌ {e.Source} failed: {e.ErrorCode}");

        if (!IsRecording)
        {
            return;
        }

        var message = DescribeRecognitionFailure(e);
        await StopRecordingAsync();
        Status = message;
    }

    private static string DescribeRecognitionFailure(RecognitionFailedEventArgs e)
    {
        var reason = e.ErrorCode switch
        {
            "AuthenticationFailure" => "Azure rejected the key or region - check the Settings tab",
            "Forbidden" => "Azure denied access - check that the Speech resource and key are valid",
            "ConnectionFailure" or "ServiceTimeout" or "ServiceUnavailable" =>
                "Cannot reach Azure Speech - check your internet connection",
            "TooManyRequests" => "Azure Speech quota exceeded - try again later",
            "BadRequest" => "Azure Speech rejected the request - check the language and audio settings",
            _ => $"Azure Speech error ({e.ErrorCode})"
        };

        return $"⚠️ {e.Source} stopped: {reason}";
    }

    private void HandleTranscriptionUpdated(TranscriptionSegmentEventArgs e)
    {
        _document.Segments.Add(e.Segment);
        CurrentTranscript += e.Segment.ToFormattedString(IncludeTimestamps) + Environment.NewLine;
        PartialTranscript = string.Empty;

        if (!IsRecording)
        {
            return;
        }

        var speakerInfo = DetectSpeakers && !string.IsNullOrEmpty(e.Segment.SpeakerId)
            ? $", Speaker: {e.Segment.SpeakerId}"
            : "";
        Status = $"Transcribing... (Segments: {_document.Segments.Count}{speakerInfo})";
    }

    private void HandleTranslationUpdated(TranslationResultEventArgs e)
    {
        var segment = new TranscriptionSegment
        {
            Text = e.Result.TranslatedText,
            Timestamp = e.Result.Timestamp,
            Duration = e.Result.Duration
        };

        _translationDocument.Segments.Add(segment);
        CurrentTranslation += segment.ToFormattedString(IncludeTimestamps) + Environment.NewLine;
        PartialTranslation = string.Empty;
    }

    private void RefreshDisplay()
    {
        CurrentTranscript = FormatSegments(_document);
        CurrentTranslation = FormatSegments(_translationDocument);
        _logger.Log(LogLevel.Debug, $"Transcript display refreshed with IncludeTimestamps={IncludeTimestamps}");
    }

    private string FormatSegments(TranscriptionDocument document) =>
        string.Concat(document.Segments.Select(s => s.ToFormattedString(IncludeTimestamps) + Environment.NewLine));

    private async Task StartRecordingAsync()
    {
        _logger.Log("Starting recording process...");
        ClearTranscript();

        await (_recordingCts?.CancelAsync() ?? Task.CompletedTask);
        _recordingCts?.Dispose();
        _recordingCts = new CancellationTokenSource();

        IsMicrophoneReady = false;
        RecordingHint = "Preparing microphone... please wait";
        IsRecording = true;
        Status = "Initializing services...";

        try
        {
            var settings = await _settingsService.LoadSettingsAsync(_recordingCts.Token);
            var startTime = DateTime.Now;

            _document = new TranscriptionDocument
            {
                StartTime = startTime,
                Language = settings.SpeechLanguage,
                IncludeTimestamps = IncludeTimestamps
            };
            _translationDocument = new TranscriptionDocument
            {
                StartTime = startTime,
                Language = SelectedTargetLanguage,
                IncludeTimestamps = IncludeTimestamps
            };

            var options = new TranscriptionOptions
            {
                Language = settings.SpeechLanguage,
                EnableProfanityFilter = true,
                EnableWordLevelTimestamps = true,
                DetectSpeakers = DetectSpeakers
            };

            await _transcriptionService.StartTranscriptionAsync(options, _recordingCts.Token);

            if (EnableTranslation)
            {
                await _translationService.StartTranslationAsync(
                    options.Language,
                    SelectedTargetLanguage,
                    _recordingCts.Token);
            }

            Status = "Waiting for microphone...";
            await _audioCaptureService.StartCapturingAsync(_recordingCts.Token);

            // Wireless headsets may need a few seconds before they send audio; anything said earlier is lost.
            if (!await _audioCaptureService.WaitForMicrophoneReadyAsync(TimeoutConstants.FirstAudioTimeout, _recordingCts.Token))
            {
                RecordingHint = "The microphone is not sending audio - check the device";
                Status = "⚠️ The microphone is not sending audio yet - check the device. Recording continues.";
                return;
            }

            IsMicrophoneReady = true;
            RecordingHint = "Listening - speak now";

            var featuresInfo = DetectSpeakers ? " (Speaker detection enabled)" : "";
            Status = $"Recording in progress... Speak now!{featuresInfo}";
            _logger.Log($"All services started successfully. DetectSpeakers={DetectSpeakers}");
        }
        catch (Exception ex)
        {
            _logger.Log($"❌ Error in StartRecordingAsync: {ex.GetType().Name} - {ex.Message}");
            await StopRecordingAsync();
            throw;
        }
    }

    private async Task StopRecordingAsync()
    {
        if (!IsRecording || _isStopping)
        {
            return;
        }

        _isStopping = true;
        _logger.Log("Stopping recording process...");
        Status = "Stopping...";

        using var stopCts = new CancellationTokenSource(TimeoutConstants.OperationTimeout);

        try
        {
            await _audioCaptureService.StopCapturingAsync(stopCts.Token);

            // Give the Speech SDK time to deliver the final result for the last phrase.
            await Task.Delay(AudioConstants.StopDelayMilliseconds, stopCts.Token);

            await _transcriptionService.StopTranscriptionAsync(stopCts.Token);

            // Always stop: the user may have unticked "Enable Translation" while recording.
            await _translationService.StopTranslationAsync(stopCts.Token);

            var endTime = DateTime.Now;
            _document.EndTime = endTime;
            _translationDocument.EndTime = endTime;

            Status = _document.Segments.Count > 0
                ? $"Recording stopped. {_document.Segments.Count} segments captured."
                : "Recording stopped. No speech was recognized.";

            _logger.Log("All services stopped successfully.");
        }
        catch (OperationCanceledException)
        {
            Status = "Stop operation timed out or was cancelled";
            _logger.Log("Stop recording was cancelled or timed out");
        }
        catch (ObjectDisposedException ex)
        {
            Status = "Error: resources already disposed";
            _logger.Log($"Resources disposed during stop: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            Status = $"Invalid operation while stopping: {ex.Message}";
            _logger.Log($"Invalid operation stopping recording: {ex.Message}");
        }
        finally
        {
            await (_recordingCts?.CancelAsync() ?? Task.CompletedTask);
            _recordingCts?.Dispose();
            _recordingCts = null;
            PartialTranscript = string.Empty;
            PartialTranslation = string.Empty;
            IsMicrophoneReady = false;
            RecordingHint = string.Empty;
            IsRecording = false;
            _isStopping = false;
        }
    }

    private async Task SaveTranscriptAsync()
    {
        Status = "Saving transcript...";

        using var saveCts = new CancellationTokenSource(TimeoutConstants.SaveTimeout);

        try
        {
            _document.IncludeTimestamps = IncludeTimestamps;

            var filePath = await _fileService.SaveTranscriptAsync(
                _document,
                SelectedOutputFormat,
                null,
                saveCts.Token);

            Status = $"Transcript saved to: {filePath}";

            if (_translationDocument.Segments.Count > 0)
            {
                _translationDocument.IncludeTimestamps = IncludeTimestamps;

                await _fileService.SaveTranscriptAsync(
                    _translationDocument,
                    SelectedOutputFormat,
                    _translationDocument.Language,
                    saveCts.Token);

                Status = $"Transcript and translation saved to: {Path.GetDirectoryName(filePath)}";
            }
        }
        catch (OperationCanceledException)
        {
            Status = "Save operation was cancelled or timed out";
            _logger.Log("Save transcript was cancelled");
        }
        catch (UnauthorizedAccessException ex)
        {
            Status = $"Access denied: {ex.Message}";
            _logger.Log($"Access denied saving transcript: {ex.Message}");
        }
        catch (IOException ex)
        {
            Status = $"File error: {ex.Message}";
            _logger.Log($"IO error saving transcript: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            Status = $"Invalid operation: {ex.Message}";
            _logger.Log($"Invalid operation saving transcript: {ex.Message}");
        }
    }

    private void ClearTranscript()
    {
        CurrentTranscript = string.Empty;
        CurrentTranslation = string.Empty;
        PartialTranscript = string.Empty;
        PartialTranslation = string.Empty;
        _document = new TranscriptionDocument();
        _translationDocument = new TranscriptionDocument();
        Status = "Ready to record";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _canSave.Dispose();
        _canClear.Dispose();
        _canSelectTargetLanguage.Dispose();
        _recordingCts?.Cancel();
        _recordingCts?.Dispose();

        _disposed = true;
    }
}
