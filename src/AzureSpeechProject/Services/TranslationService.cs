using AzureSpeechProject.Extensions;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using AzureSpeechProject.Models.Events;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.CognitiveServices.Speech.Translation;

namespace AzureSpeechProject.Services;

/// <summary>
/// Streams captured audio to Azure Speech translation and raises <see cref="OnTranslationUpdated"/> for every
/// final translated phrase. Events are raised on Speech SDK threads; consumers marshal to the UI thread themselves.
/// </summary>
internal sealed class TranslationService : IDisposable
{
    private const string SourceName = "Translation";

    private readonly ILogger _logger;
    private readonly FirstResultLatencyTracker _latency;
    private readonly ISettingsService _settingsService;
    private readonly AudioCaptureService _audioCaptureService;
    private TranslationRecognizer? _recognizer;
    private PushAudioInputStream? _audioStream;
    private string _targetLanguage = string.Empty;
    private bool _isTranslating;
    private bool _disposed;
    private CancellationTokenSource? _translationCts;

    public event EventHandler<TranslationResultEventArgs>? OnTranslationUpdated;

    public event EventHandler<RecognitionFailedEventArgs>? RecognitionFailed;

    /// <summary>Live translation of the phrase in progress (not saved; superseded by <see cref="OnTranslationUpdated"/>).</summary>
    public event EventHandler<InterimResultEventArgs>? InterimResultUpdated;

    public TranslationService(ILogger logger, ISettingsService settingsService, AudioCaptureService audioCaptureService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _latency = new FirstResultLatencyTracker(_logger, TimeProvider.System, SourceName);
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _audioCaptureService = audioCaptureService ?? throw new ArgumentNullException(nameof(audioCaptureService));
        _logger.Log("TranslationService initialized");
    }

    public async Task StartTranslationAsync(
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        cancellationToken.ThrowIfCancellationRequested();

        if (_isTranslating)
        {
            _logger.Log("Translation is already in progress.");
            return;
        }

        _logger.Log($"Starting translation from {sourceLanguage} to {targetLanguage}");

        try
        {
            var settings = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrEmpty(settings.Region) || string.IsNullOrEmpty(settings.Key))
            {
                throw new InvalidOperationException("Azure Speech credentials are not configured in settings");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var config = SpeechTranslationConfig.FromSubscription(settings.Key, settings.Region);
            config.SpeechRecognitionLanguage = sourceLanguage;
            config.AddTargetLanguage(targetLanguage);
            _targetLanguage = targetLanguage;

            var audioFormat = AudioStreamFormat.GetWaveFormatPCM(
                (uint)settings.SampleRate,
                (byte)settings.BitsPerSample,
                (byte)settings.Channels);

            _audioStream = AudioInputStream.CreatePushStream(audioFormat);
            var audioConfig = AudioConfig.FromStreamInput(_audioStream);
            _recognizer = new TranslationRecognizer(config, audioConfig);
            _recognizer.Recognizing += OnRecognizing;
            _recognizer.Recognized += OnRecognized;
            _recognizer.Canceled += OnCanceled;
            _recognizer.SessionStarted += OnSessionStarted;
            _recognizer.SessionStopped += OnSessionStopped;

            _translationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            await _recognizer.StartContinuousRecognitionAsync().ConfigureAwait(false);

            _audioCaptureService.AudioCaptured += OnAudioCaptured;
            _latency.Start();
            _isTranslating = true;
            _logger.Log("Translation service is now listening for audio data.");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Translation start was cancelled");
            await CleanupTranslationAsync().ConfigureAwait(false);
            throw;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Invalid operation starting translation: {ex.Message}");
            await CleanupTranslationAsync().ConfigureAwait(false);
            throw;
        }
        catch (ArgumentException ex)
        {
            _logger.Log($"Invalid argument starting translation: {ex.Message}");
            await CleanupTranslationAsync().ConfigureAwait(false);
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log($"Unauthorized access starting translation: {ex.Message}");
            await CleanupTranslationAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task StopTranslationAsync(CancellationToken cancellationToken = default)
    {
        if (!_isTranslating)
        {
            return;
        }

        _logger.Log("Stopping translation service...");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Close the stream first (end of audio) so the SDK can still deliver the final translated phrase
            // while recognition stops; result callbacks stay enabled until cleanup.
            try
            {
                _audioStream?.Close();
            }
            catch (ObjectDisposedException ex)
            {
                _logger.Log($"Audio stream already disposed: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                _logger.Log($"Invalid operation closing translation audio stream: {ex.Message}");
            }

            await CleanupTranslationAsync().ConfigureAwait(false);
            _logger.Log("Translation service stopped.");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Translation stop was cancelled");
            throw;
        }
    }

    private void OnAudioCaptured(object? sender, AudioCapturedEventArgs e)
    {
        if (!_isTranslating || _audioStream == null || _translationCts?.Token.IsCancellationRequested == true)
        {
            return;
        }

        try
        {
            _audioStream.Write(e.AudioData);
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Log($"Audio stream disposed while writing: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Invalid operation writing audio data to translation: {ex.Message}");
        }
        catch (IOException ex)
        {
            _logger.Log($"IO error writing audio data to translation: {ex.Message}");
        }
    }

    private void OnRecognizing(object? sender, TranslationRecognitionEventArgs e)
    {
        if (_translationCts?.Token.IsCancellationRequested == true ||
            !e.Result.Translations.TryGetValue(_targetLanguage, out var partialTranslation) ||
            string.IsNullOrWhiteSpace(partialTranslation))
        {
            return;
        }

        // Not logged: interim text is user speech and arrives several times per second.
        _latency.OnInterim();
        InterimResultUpdated?.Invoke(this, new InterimResultEventArgs(partialTranslation));
    }

    private void OnRecognized(object? sender, TranslationRecognitionEventArgs e)
    {
        if (e.Result.Reason == ResultReason.NoMatch)
        {
            _logger.Log($"Translation: no speech recognized ({NoMatchDetails.FromResult(e.Result).Reason}, {e.Result.Duration.TotalSeconds:F1} s of audio)");
        }

        if (_translationCts?.Token.IsCancellationRequested == true ||
            e.Result.Reason != ResultReason.TranslatedSpeech ||
            !e.Result.Translations.TryGetValue(_targetLanguage, out var translatedText) ||
            string.IsNullOrWhiteSpace(translatedText))
        {
            // Silence or noise comes back as TranslatedSpeech with empty text; there is nothing to show.
            return;
        }

        _logger.Log($"Translated phrase ({_targetLanguage}, {translatedText.Length} chars)");
        _latency.OnFinal();
        OnTranslationUpdated?.Invoke(this, new TranslationResultEventArgs(new TranslationResult
        {
            TranslatedText = translatedText,
            Timestamp = DateTime.Now,
            Duration = e.Result.Duration
        }));
    }

    private void OnCanceled(object? sender, TranslationRecognitionCanceledEventArgs e)
    {
        _logger.Log($"Translation CANCELED: Reason={e.Reason}");

        if (e.Reason != CancellationReason.Error)
        {
            return;
        }

        _logger.Log($"CANCELED: ErrorCode={e.ErrorCode}, ErrorDetails={e.ErrorDetails}");
        RecognitionFailed?.Invoke(this,
            new RecognitionFailedEventArgs(SourceName, e.ErrorCode.ToString(), e.ErrorDetails));
    }

    private void OnSessionStarted(object? sender, SessionEventArgs e) =>
        _logger.Log($"Translation session started: {e.SessionId}");

    private void OnSessionStopped(object? sender, SessionEventArgs e) =>
        _logger.Log($"Translation session stopped: {e.SessionId}");

    private async Task CleanupTranslationAsync()
    {
        _audioCaptureService.AudioCaptured -= OnAudioCaptured;

        if (_recognizer != null)
        {
            try
            {
                await _recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException ex)
            {
                _logger.Log($"Recognizer already disposed during cleanup: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                _logger.Log($"Invalid operation stopping translation recognizer: {ex.Message}");
            }

            DetachAndDisposeRecognizer();
        }

        try
        {
            _audioStream?.Dispose();
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Log($"Audio stream already disposed: {ex.Message}");
        }

        _audioStream = null;
        _translationCts?.Dispose();
        _translationCts = null;
        _isTranslating = false;
    }

    private void DetachAndDisposeRecognizer()
    {
        if (_recognizer == null)
        {
            return;
        }

        _recognizer.Recognizing -= OnRecognizing;
        _recognizer.Recognized -= OnRecognized;
        _recognizer.Canceled -= OnCanceled;
        _recognizer.SessionStarted -= OnSessionStarted;
        _recognizer.SessionStopped -= OnSessionStopped;
        _recognizer.Dispose();
        _recognizer = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _audioCaptureService.AudioCaptured -= OnAudioCaptured;
        _translationCts?.Cancel();
        _translationCts?.Dispose();
        _translationCts = null;
        DetachAndDisposeRecognizer();
        _audioStream?.Dispose();
        _audioStream = null;

        _disposed = true;
    }
}
