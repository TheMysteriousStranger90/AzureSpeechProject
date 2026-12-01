using AzureSpeechProject.Constants;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using AzureSpeechProject.Models.Events;
using NAudio.Wave;

namespace AzureSpeechProject.Services;

/// <summary>
/// Captures microphone audio and raises <see cref="AudioCaptured"/> while a recording is running.
/// The device and the recording are separate: with "Keep microphone ready" the device stays open between
/// recordings (audio is discarded), so headsets that need seconds to start streaming are ready when Start is pressed.
/// </summary>
internal sealed class AudioCaptureService : IMicrophoneStandby, IDisposable
{
    private const double SpeechLevelDbfs = -40.0;

    private readonly ILogger _logger;
    private readonly ISettingsService _settingsService;
    private readonly IAudioInputDeviceService _inputDevices;
    private readonly SemaphoreSlim _captureLock = new(1, 1);

    // Device state (changed under _captureLock; read by the NAudio callback thread).
    private WaveInEvent? _waveIn;
    private string? _openDeviceKey;
    private string _openDeviceName = string.Empty;
    private int _openDeviceNumber = MicrophoneSelector.SystemDefaultDeviceNumber;
    private volatile bool _deviceStopped;
    private StreamReadinessDetector? _readiness;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _deviceOpenedTimestamp;
    private TimeSpan _readyDelay;

    // Recording state.
    private volatile bool _isCapturing;
    private bool _disposed;
    private CancellationTokenSource? _captureCts;
    private long _totalBytesProcessed;
    private long _captureStartTimestamp;

    // Level diagnostics (NAudio callback thread only): per-second Debug line plus a summary when capture stops.
    private int _bytesPerSecond;
    private int _windowBytes;
    private double _windowPeakDbfs = AudioLevelMeter.SilenceDbfs;
    private double _recordingPeakDbfs = AudioLevelMeter.SilenceDbfs;
    private int _measuredSeconds;
    private int _loudSeconds;

    public AudioCaptureService(ILogger logger, ISettingsService settingsService, IAudioInputDeviceService inputDevices)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _inputDevices = inputDevices ?? throw new ArgumentNullException(nameof(inputDevices));
        _logger.Log("AudioCaptureService initialized");
    }

    public event EventHandler<AudioCapturedEventArgs>? AudioCaptured;

    public async Task StartCapturingAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (_isCapturing)
        {
            _logger.Log("Audio capture is already in progress");
            return;
        }

        await _captureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            var reused = await EnsureDeviceOpenAsync(settings).ConfigureAwait(false);

            _captureCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Interlocked.Exchange(ref _totalBytesProcessed, 0);
            ResetLevelDiagnostics(_waveIn!.WaveFormat.AverageBytesPerSecond);
            _captureStartTimestamp = TimeProvider.System.GetTimestamp();
            _isCapturing = true;

            _logger.Log(
                $"✅ Audio capture started on '{_openDeviceName}': {settings.SampleRate}Hz, {settings.BitsPerSample}-bit, " +
                $"{settings.Channels} channel(s){(reused ? " (microphone was kept ready)" : string.Empty)}");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Audio capture start was cancelled");
            await CloseDeviceAsync().ConfigureAwait(false);
            throw;
        }
        catch (InvalidOperationException)
        {
            await CloseDeviceAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _captureLock.Release();
        }
    }

    /// <summary>
    /// Waits until the microphone streams audio in real time. Wireless headsets can deliver nothing, or only a
    /// trickle, for several seconds after being opened; speech in that window is lost, so callers should not prompt
    /// the user to speak before this completes. Completes at once when the microphone was kept ready.
    /// Returns false if the stream did not become ready within the timeout.
    /// </summary>
    public async Task<bool> WaitForMicrophoneReadyAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            await _ready.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            _logger.Log($"🎤 Microphone streaming in real time {_readyDelay.TotalSeconds:F1} s after it was opened");
            return true;
        }
        catch (TimeoutException)
        {
            _logger.Log(LogLevel.Warning, $"⚠️ Microphone is not streaming audio within {timeout.TotalSeconds:F0} s");
            return false;
        }
    }

    public async Task StopCapturingAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || (!_isCapturing && _waveIn == null))
        {
            return;
        }

        await _captureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var recordedFor = TimeProvider.System.GetElapsedTime(_captureStartTimestamp);
            var wasCapturing = _isCapturing;
            _isCapturing = false;
            await (_captureCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
            _captureCts?.Dispose();
            _captureCts = null;

            if (wasCapturing)
            {
                _logger.Log($"✅ Audio capture stopped. Total bytes processed: {Interlocked.Read(ref _totalBytesProcessed)}");
                _logger.Log(
                    $"🔊 Audio level summary: peak {_recordingPeakDbfs:F1} dBFS, {_loudSeconds} of {_measuredSeconds} s above {SpeechLevelDbfs:F0} dBFS");
                LogDeliveredAudio(recordedFor);
            }

            var settings = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            if (!_deviceStopped && _waveIn != null && ShouldKeepReady(settings, _openDeviceNumber, out var reason))
            {
                _logger.Log($"🎤 Microphone kept open for the next recording ({reason})");
            }
            else
            {
                await CloseDeviceAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Audio capture stop was cancelled");
            throw;
        }
        finally
        {
            _captureLock.Release();
        }
    }

    public async Task ApplyStandbyAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _captureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_isCapturing)
            {
                return; // Applied when the recording stops.
            }

            var settings = await _settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            var (deviceNumber, _) = SelectDevice(settings.MicrophoneDeviceName);
            if (ShouldKeepReady(settings, deviceNumber, out var reason))
            {
                if (!await EnsureDeviceOpenAsync(settings).ConfigureAwait(false))
                {
                    _logger.Log($"🎤 Keeping microphone '{_openDeviceName}' ready between recordings ({reason})");
                }
            }
            else if (_waveIn != null)
            {
                await CloseDeviceAsync().ConfigureAwait(false);
                _logger.Log($"🎤 Microphone closed between recordings ({reason})");
            }
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log(LogLevel.Warning, $"⚠️ Could not keep the microphone ready: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            _logger.Log(LogLevel.Debug, "Microphone standby update was cancelled");
        }
        finally
        {
            _captureLock.Release();
        }
    }

    /// <summary>Opens the device for <paramref name="settings"/>, or reuses it if already open. Returns true if reused.</summary>
    private async Task<bool> EnsureDeviceOpenAsync(AppSettings settings)
    {
        var (deviceNumber, deviceName) = SelectDevice(settings.MicrophoneDeviceName);
        var key = $"{deviceNumber}|{settings.SampleRate}|{settings.BitsPerSample}|{settings.Channels}";

        if (_waveIn != null && !_deviceStopped && key == _openDeviceKey)
        {
            return true;
        }

        await CloseDeviceAsync().ConfigureAwait(false);

        var waveIn = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(settings.SampleRate, settings.BitsPerSample, settings.Channels),
            BufferMilliseconds = AudioConstants.BufferMilliseconds
        };

        _readiness = new StreamReadinessDetector(TimeProvider.System, waveIn.WaveFormat.AverageBytesPerSecond);
        _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _deviceOpenedTimestamp = TimeProvider.System.GetTimestamp();
        _deviceStopped = false;
        waveIn.DataAvailable += WaveIn_DataAvailable;
        waveIn.RecordingStopped += WaveIn_RecordingStopped;

        // Assigned before StartRecording so the callbacks (filtered by sender) see the very first buffers.
        _waveIn = waveIn;
        _openDeviceKey = key;
        _openDeviceName = deviceName;
        _openDeviceNumber = deviceNumber;

        _logger.Log($"🎤 Opening microphone '{deviceName}'...");
        try
        {
            waveIn.StartRecording();
        }
        catch (NAudio.MmException ex)
        {
            _waveIn = null;
            _openDeviceKey = null;
            DetachAndDispose(waveIn);
            _logger.Log(LogLevel.Error, $"❌ NAudio microphone error: {ex.Message} ({ex.Result})");
            throw new InvalidOperationException(
                "Cannot access microphone. Please check: 1) No other app is using it, 2) Windows microphone permissions are enabled, 3) Microphone is properly connected.",
                ex);
        }

        return false;
    }

    private async Task CloseDeviceAsync()
    {
        var waveIn = _waveIn;
        _waveIn = null;
        _openDeviceKey = null;
        _isCapturing = false;

        if (waveIn == null)
        {
            return;
        }

        try
        {
            // Not cancellable on purpose: an interrupted close would leave the microphone open.
            await Task.Run(waveIn.StopRecording, CancellationToken.None).ConfigureAwait(false);
        }
        catch (NAudio.MmException ex)
        {
            _logger.Log(LogLevel.Warning, $"Error stopping microphone: {ex.Message}");
        }

        DetachAndDispose(waveIn);
        _logger.Log("Audio capture stopped");
    }

    private void DetachAndDispose(WaveInEvent waveIn)
    {
        waveIn.DataAvailable -= WaveIn_DataAvailable;
        waveIn.RecordingStopped -= WaveIn_RecordingStopped;
        waveIn.Dispose();
    }

    private void WaveIn_DataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || !ReferenceEquals(sender, _waveIn))
        {
            return;
        }

        if (!_ready.Task.IsCompleted && _readiness?.OnData(e.BytesRecorded) == true)
        {
            _readyDelay = TimeProvider.System.GetElapsedTime(_deviceOpenedTimestamp);
            _ready.TrySetResult();
        }

        // Outside a recording (microphone kept ready) the audio is discarded right here.
        if (_disposed || !_isCapturing || _captureCts?.Token.IsCancellationRequested != false)
        {
            return;
        }

        try
        {
            // NAudio reuses e.Buffer for the next chunk, so take one private copy here; subscribers share it read-only.
            var audioData = e.Buffer.AsSpan(0, e.BytesRecorded).ToArray();

            Interlocked.Add(ref _totalBytesProcessed, e.BytesRecorded);
            TrackLevel(audioData);

            AudioCaptured?.Invoke(this, new AudioCapturedEventArgs(audioData));
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Log($"Audio processing stopped due to disposal: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            _logger.Log($"Invalid argument in audio processing: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log($"Invalid operation in WaveIn_DataAvailable: {ex.Message}");
        }
    }

    private void WaveIn_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, _waveIn))
        {
            return; // A device closed on purpose.
        }

        // The device stopped on its own (unplugged, driver reset); it is reopened on the next Start or standby update.
        _deviceStopped = true;
        _logger.Log(LogLevel.Warning,
            $"⚠️ Microphone stopped unexpectedly{(e.Exception != null ? $": {e.Exception.Message}" : string.Empty)}");
    }

    /// <summary>Applies the "Keep microphone ready" mode; Automatic keeps Bluetooth microphones open.</summary>
    private bool ShouldKeepReady(AppSettings settings, int deviceNumber, out string reason)
    {
        var isBluetooth = settings.MicrophoneStandby == MicrophoneStandbyMode.Automatic &&
                          _inputDevices.IsBluetooth(deviceNumber);
        var keepReady = MicrophoneStandbyPolicy.ShouldKeepReady(settings.MicrophoneStandby, isBluetooth);

        reason = settings.MicrophoneStandby switch
        {
            MicrophoneStandbyMode.Automatic when isBluetooth => "Automatic: Bluetooth microphone",
            MicrophoneStandbyMode.Automatic => "Automatic: not a Bluetooth microphone",
            _ => $"Keep microphone ready: {settings.MicrophoneStandby}"
        };
        return keepReady;
    }

    private (int DeviceNumber, string DeviceName) SelectDevice(string preferredDeviceName)
    {
        var connected = _inputDevices.GetInputDeviceNames();
        var deviceNumber = MicrophoneSelector.Resolve(preferredDeviceName, connected);

        if (deviceNumber != MicrophoneSelector.SystemDefaultDeviceNumber)
        {
            return (deviceNumber, connected[deviceNumber]);
        }

        if (!string.IsNullOrWhiteSpace(preferredDeviceName))
        {
            _logger.Log(LogLevel.Warning,
                $"⚠️ Selected microphone '{preferredDeviceName}' is not connected, using the Windows default input device");
        }

        return (MicrophoneSelector.SystemDefaultDeviceNumber, "Windows default input device");
    }

    private void LogDeliveredAudio(TimeSpan recordedFor)
    {
        if (_bytesPerSecond <= 0)
        {
            return;
        }

        var audioSeconds = (double)Interlocked.Read(ref _totalBytesProcessed) / _bytesPerSecond;
        var missingSeconds = recordedFor.TotalSeconds - audioSeconds;
        var message =
            $"Microphone delivered {audioSeconds:F1} s of audio in {recordedFor.TotalSeconds:F1} s of recording";

        if (missingSeconds > 1.0)
        {
            _logger.Log(LogLevel.Warning,
                $"⚠️ {message}: {missingSeconds:F1} s missing (device start-up delay or dropouts; speech in that time is lost)");
        }
        else
        {
            _logger.Log($"🎤 {message}");
        }
    }

    private void ResetLevelDiagnostics(int bytesPerSecond)
    {
        _bytesPerSecond = bytesPerSecond;
        _windowBytes = 0;
        _windowPeakDbfs = AudioLevelMeter.SilenceDbfs;
        _recordingPeakDbfs = AudioLevelMeter.SilenceDbfs;
        _measuredSeconds = 0;
        _loudSeconds = 0;
    }

    private void TrackLevel(byte[] pcm16)
    {
        var level = AudioLevelMeter.Measure(pcm16);
        _windowPeakDbfs = Math.Max(_windowPeakDbfs, level.PeakDbfs);
        _recordingPeakDbfs = Math.Max(_recordingPeakDbfs, level.PeakDbfs);
        _windowBytes += pcm16.Length;

        if (_bytesPerSecond <= 0 || _windowBytes < _bytesPerSecond)
        {
            return;
        }

        _measuredSeconds++;
        if (_windowPeakDbfs >= SpeechLevelDbfs)
        {
            _loudSeconds++;
        }

        _logger.Log(LogLevel.Debug, $"Audio level: peak {_windowPeakDbfs:F1} dBFS");
        _windowBytes = 0;
        _windowPeakDbfs = AudioLevelMeter.SilenceDbfs;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isCapturing = false;
        _captureCts?.Cancel();
        _captureCts?.Dispose();
        _captureCts = null;

        var waveIn = _waveIn;
        _waveIn = null;
        if (waveIn != null)
        {
            waveIn.StopRecording();
            DetachAndDispose(waveIn);
        }

        _captureLock.Dispose();
        _logger.Log("AudioCaptureService disposed");
    }
}
