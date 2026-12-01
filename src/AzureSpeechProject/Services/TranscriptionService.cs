using AzureSpeechProject.Extensions;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using AzureSpeechProject.Models.Events;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.CognitiveServices.Speech.Transcription;

namespace AzureSpeechProject.Services;

/// <summary>
/// Streams captured audio to Azure Speech (plain recognition or conversation transcription with speaker
/// diarization) and raises <see cref="OnTranscriptionUpdated"/> for every final segment.
/// Events are raised on Speech SDK threads; consumers marshal to the UI thread themselves.
/// </summary>
internal sealed class TranscriptionService : IDisposable
{
    private const string SourceName = "Transcription";

    private readonly ISettingsService _settingsService;
    private readonly AudioCaptureService _audioCapture;
    private readonly ILogger _logger;
    private readonly FirstResultLatencyTracker _latency;

    private bool _isTranscribing;
    private PushAudioInputStream? _audioInputStream;
    private SpeechRecognizer? _recognizer;
    private ConversationTranscriber? _conversationTranscriber;
    private bool _disposed;
    private CancellationTokenSource? _transcriptionCts;

    public event EventHandler<TranscriptionSegmentEventArgs>? OnTranscriptionUpdated;

    public event EventHandler<RecognitionFailedEventArgs>? RecognitionFailed;

    /// <summary>Live hypothesis for the phrase in progress (not saved; superseded by <see cref="OnTranscriptionUpdated"/>).</summary>
    public event EventHandler<InterimResultEventArgs>? InterimResultUpdated;

    public TranscriptionService(
        ISettingsService settingsService,
        AudioCaptureService audioCapture,
        ILogger logger)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _audioCapture = audioCapture ?? throw new ArgumentNullException(nameof(audioCapture));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _latency = new FirstResultLatencyTracker(_logger, TimeProvider.System, SourceName);
        _logger.Log("TranscriptionService initialized");
    }

    public async Task StartTranscriptionAsync(TranscriptionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (_isTranscribing)
        {
            _logger.Log("Transcription is already in progress.");
            return;
        }

        _logger.Log($"Starting Azure Speech transcription (DetectSpeakers={options.DetectSpeakers})...");

        try
        {
            var settings = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrEmpty(settings.Region) || string.IsNullOrEmpty(settings.Key))
            {
                throw new InvalidOperationException("Azure Speech credentials are not configured in settings");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var speechConfig = CreateSpeechConfig(settings, options);
            _audioInputStream = CreateAudioStream(settings);
            var audioConfig = AudioConfig.FromStreamInput(_audioInputStream);

            if (options.DetectSpeakers)
            {
                // DiarizeIntermediateResults is deliberately NOT enabled: it makes the service identify the speaker
                // before sending live text, which held back the first phrase's live text for 6-13 s. Live text does
                // not show the speaker anyway; final phrases still carry the SpeakerId.
                _conversationTranscriber = new ConversationTranscriber(speechConfig, audioConfig);
                _conversationTranscriber.Transcribing += OnConversationTranscribing;
                _conversationTranscriber.Transcribed += OnConversationTranscribed;
                _conversationTranscriber.Canceled += OnConversationCanceled;
                _conversationTranscriber.SessionStarted += OnSessionStarted;
                _conversationTranscriber.SessionStopped += OnSessionStopped;

                await _conversationTranscriber.StartTranscribingAsync().ConfigureAwait(false);
                _logger.Log("Conversation transcription with speaker detection started");
            }
            else
            {
                _recognizer = new SpeechRecognizer(speechConfig, audioConfig);
                _recognizer.Recognizing += OnRecognizing;
                _recognizer.Recognized += OnRecognized;
                _recognizer.Canceled += OnCanceled;
                _recognizer.SessionStarted += OnSessionStarted;
                _recognizer.SessionStopped += OnSessionStopped;

                await _recognizer.StartContinuousRecognitionAsync().ConfigureAwait(false);
                _logger.Log("Basic speech recognition started");
            }

            _transcriptionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _audioCapture.AudioCaptured += OnAudioCaptured;
            _latency.Start();
            _isTranscribing = true;
            _logger.Log("Transcription service is now listening for audio data.");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Transcription start was cancelled");
            await CleanupTranscriptionAsync().ConfigureAwait(false);
            throw;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Error starting transcription: {ex.Message}");
            await CleanupTranscriptionAsync().ConfigureAwait(false);
            throw;
        }
        catch (ArgumentException ex)
        {
            _logger.Log($"Invalid argument starting transcription: {ex.Message}");
            await CleanupTranscriptionAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task StopTranscriptionAsync(CancellationToken cancellationToken = default)
    {
        if (!_isTranscribing)
        {
            return;
        }

        _logger.Log("Stopping transcription service...");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Close the stream first (end of audio) so the SDK can still deliver the final result for the last
            // phrase while recognition stops; segment callbacks stay enabled until cleanup.
            try
            {
                _audioInputStream?.Close();
            }
            catch (ObjectDisposedException ex)
            {
                _logger.Log($"Error closing audio stream: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                _logger.Log($"Invalid operation closing audio stream: {ex.Message}");
            }

            await CleanupTranscriptionAsync().ConfigureAwait(false);
            _logger.Log("Transcription service stopped.");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Transcription stop was cancelled");
            throw;
        }
    }

    private SpeechConfig CreateSpeechConfig(AppSettings settings, TranscriptionOptions options)
    {
        var speechConfig = SpeechConfig.FromSubscription(settings.Key, settings.Region);
        speechConfig.SpeechRecognitionLanguage = options.Language;
        speechConfig.SetProperty(PropertyId.SpeechServiceResponse_PostProcessingOption, "TrueText");
        speechConfig.SetProfanity(options.EnableProfanityFilter ? ProfanityOption.Masked : ProfanityOption.Raw);

        if (options.EnableWordLevelTimestamps)
        {
            speechConfig.RequestWordLevelTimestamps();
        }

        _logger.Log(LogLevel.Debug, $"Speech config - Language: {speechConfig.SpeechRecognitionLanguage}, Region: {settings.Region}");
        return speechConfig;
    }

    private PushAudioInputStream CreateAudioStream(AppSettings settings)
    {
        var audioFormat = AudioStreamFormat.GetWaveFormatPCM(
            (uint)settings.SampleRate,
            (byte)settings.BitsPerSample,
            (byte)settings.Channels);

        _logger.Log(
            $"Audio format - SampleRate: {settings.SampleRate}, BitsPerSample: {settings.BitsPerSample}, Channels: {settings.Channels}");

        return AudioInputStream.CreatePushStream(audioFormat);
    }

    private void OnAudioCaptured(object? sender, AudioCapturedEventArgs e)
    {
        if (!_isTranscribing || _audioInputStream == null || _transcriptionCts?.Token.IsCancellationRequested == true)
        {
            return;
        }

        try
        {
            _audioInputStream.Write(e.AudioData);
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Log($"❌ Audio stream disposed: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"❌ Error writing audio data: {ex.Message}");
        }
    }

    private void OnRecognizing(object? sender, SpeechRecognitionEventArgs e) => PublishInterim(e.Result.Text);

    private void OnConversationTranscribing(object? sender, ConversationTranscriptionEventArgs e) =>
        PublishInterim(e.Result.Text);

    private void PublishInterim(string text)
    {
        if (_transcriptionCts?.Token.IsCancellationRequested == true || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // Not logged: interim text is user speech and arrives several times per second.
        _latency.OnInterim();
        InterimResultUpdated?.Invoke(this, new InterimResultEventArgs(text));
    }

    private void OnRecognized(object? sender, SpeechRecognitionEventArgs e)
    {
        LogUnrecognized(e.Result);
        PublishSegment(e.Result.Reason, e.Result.Text, e.Result.Duration, speakerId: null);
    }

    private void OnConversationTranscribed(object? sender, ConversationTranscriptionEventArgs e)
    {
        LogUnrecognized(e.Result);
        PublishSegment(e.Result.Reason, e.Result.Text, e.Result.Duration, e.Result.SpeakerId);
    }

    /// <summary>
    /// Why a phrase produced no text: NoMatch carries a reason (InitialSilenceTimeout = only silence,
    /// InitialBabbleTimeout = only noise, NotRecognized = speech the model could not decode). Never logs text.
    /// </summary>
    private void LogUnrecognized(RecognitionResult result)
    {
        if (result.Reason == ResultReason.NoMatch)
        {
            _logger.Log($"No speech recognized ({NoMatchDetails.FromResult(result).Reason}, {result.Duration.TotalSeconds:F1} s of audio)");
        }
        else if (result.Reason == ResultReason.RecognizedSpeech && string.IsNullOrWhiteSpace(result.Text))
        {
            _logger.Log($"Speech detected but no text returned ({result.Duration.TotalSeconds:F1} s of audio)");
        }
    }

    private void PublishSegment(ResultReason reason, string text, TimeSpan duration, string? speakerId)
    {
        if (_transcriptionCts?.Token.IsCancellationRequested == true)
        {
            return;
        }

        switch (reason)
        {
            case ResultReason.RecognizedSpeech when !string.IsNullOrWhiteSpace(text):
                var segment = new TranscriptionSegment
                {
                    Text = text,
                    Timestamp = DateTime.Now,
                    Duration = duration,
                    SpeakerId = speakerId
                };
                _logger.Log($"Transcribed segment ({text.Length} chars, speaker: {speakerId ?? "n/a"})");
                _latency.OnFinal();
                OnTranscriptionUpdated?.Invoke(this, new TranscriptionSegmentEventArgs(segment));
                break;

            case ResultReason.NoMatch:
                // Already logged with its reason by LogUnrecognized.
                break;

            default:
                _logger.Log(LogLevel.Debug, $"Recognition result ignored, reason: {reason}");
                break;
        }
    }

    private void OnCanceled(object? sender, SpeechRecognitionCanceledEventArgs e) =>
        HandleCanceled(e.Reason, e.ErrorCode, e.ErrorDetails);

    private void OnConversationCanceled(object? sender, ConversationTranscriptionCanceledEventArgs e) =>
        HandleCanceled(e.Reason, e.ErrorCode, e.ErrorDetails);

    private void HandleCanceled(CancellationReason reason, CancellationErrorCode errorCode, string errorDetails)
    {
        _logger.Log($"Transcription CANCELED: Reason={reason}");

        if (reason != CancellationReason.Error)
        {
            return;
        }

        _logger.Log($"CANCELED: ErrorCode={errorCode}, ErrorDetails={errorDetails}");
        RecognitionFailed?.Invoke(this,
            new RecognitionFailedEventArgs(SourceName, errorCode.ToString(), errorDetails));
    }

    private void OnSessionStarted(object? sender, SessionEventArgs e) =>
        _logger.Log($"Transcription session started: {e.SessionId}");

    private void OnSessionStopped(object? sender, SessionEventArgs e) =>
        _logger.Log($"Transcription session stopped: {e.SessionId}");

    private async Task CleanupTranscriptionAsync()
    {
        _audioCapture.AudioCaptured -= OnAudioCaptured;

        if (_recognizer != null)
        {
            try
            {
                await _recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);
                _logger.Log("Recognition stopped successfully");
            }
            catch (ObjectDisposedException)
            {
                _logger.Log("Recognizer already disposed");
            }
            catch (InvalidOperationException ex)
            {
                _logger.Log($"Error stopping recognizer: {ex.Message}");
            }

            DetachAndDisposeRecognizer();
        }

        if (_conversationTranscriber != null)
        {
            try
            {
                await _conversationTranscriber.StopTranscribingAsync().ConfigureAwait(false);
                _logger.Log("Conversation transcription stopped successfully");
            }
            catch (ObjectDisposedException)
            {
                _logger.Log("Conversation transcriber already disposed");
            }
            catch (InvalidOperationException ex)
            {
                _logger.Log($"Error stopping conversation transcriber: {ex.Message}");
            }

            DetachAndDisposeConversationTranscriber();
        }

        try
        {
            _audioInputStream?.Dispose();
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Log($"Error disposing audio stream: {ex.Message}");
        }

        _audioInputStream = null;
        _transcriptionCts?.Dispose();
        _transcriptionCts = null;
        _isTranscribing = false;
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

    private void DetachAndDisposeConversationTranscriber()
    {
        if (_conversationTranscriber == null)
        {
            return;
        }

        _conversationTranscriber.Transcribing -= OnConversationTranscribing;
        _conversationTranscriber.Transcribed -= OnConversationTranscribed;
        _conversationTranscriber.Canceled -= OnConversationCanceled;
        _conversationTranscriber.SessionStarted -= OnSessionStarted;
        _conversationTranscriber.SessionStopped -= OnSessionStopped;
        _conversationTranscriber.Dispose();
        _conversationTranscriber = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _audioCapture.AudioCaptured -= OnAudioCaptured;
        _transcriptionCts?.Cancel();
        _transcriptionCts?.Dispose();
        _transcriptionCts = null;

        DetachAndDisposeRecognizer();
        DetachAndDisposeConversationTranscriber();

        _audioInputStream?.Dispose();
        _audioInputStream = null;

        _logger.Log("TranscriptionService disposed");
        _disposed = true;
    }
}
