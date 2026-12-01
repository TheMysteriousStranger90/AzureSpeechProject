using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AzureSpeechProject.Constants;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Models;
using System.Security.Cryptography;

namespace AzureSpeechProject.Services;

internal sealed class SettingsService : ISettingsService
{
    private readonly ILogger _logger;
    private readonly string _settingsFilePath;
    private readonly byte[] _entropy;
    private readonly Lock _cacheGate = new();
    private Task<AppSettings?>? _cachedLoad;

    private static readonly JsonSerializerOptions JsonReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public SettingsService(ILogger logger)
        : this(logger, PathConstants.AppDataFolder)
    {
    }

    /// <summary>
    /// Stores settings in <paramref name="settingsDirectory"/> instead of the per-user AppData folder (used by tests).
    /// Not public, so the DI container keeps using the AppData constructor.
    /// </summary>
    internal SettingsService(ILogger logger, string settingsDirectory)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);

        Directory.CreateDirectory(settingsDirectory);

        _settingsFilePath = Path.Combine(settingsDirectory, "settings.json");
        _entropy = SecurityConstants.GetEntropy();
    }

    /// <summary>
    /// Returns a copy of the current settings. The file is read and the key decrypted (DPAPI) only on the first call
    /// or after a failed read; later calls are served from memory until <see cref="SaveSettingsAsync"/> replaces them.
    /// A missing file yields defaults without writing anything to disk.
    /// </summary>
    public async Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Task<AppSettings?> load;
        lock (_cacheGate)
        {
            // The shared read is not tied to one caller's token; each caller only stops waiting for it.
            load = _cachedLoad ??= ReadFromDiskAsync();
        }

        AppSettings? settings;
        try
        {
            settings = await load.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.Log(LogLevel.Debug, "Settings loading was cancelled");
            throw;
        }

        if (settings is null)
        {
            // Read failed (corrupt file, IO or access error): don't cache, so the next call retries.
            lock (_cacheGate)
            {
                if (ReferenceEquals(_cachedLoad, load))
                {
                    _cachedLoad = null;
                }
            }

            return CreateDefaultSettings();
        }

        return settings with { };
    }

    private async Task<AppSettings?> ReadFromDiskAsync()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Log($"📋 Settings file not found at {_settingsFilePath}, using defaults");
                return CreateDefaultSettings();
            }

            var jsonContent = await File.ReadAllTextAsync(_settingsFilePath).ConfigureAwait(false);
            var settingsData = JsonSerializer.Deserialize<SettingsData>(jsonContent, JsonReadOptions);

            if (settingsData == null)
            {
                _logger.Log(LogLevel.Warning, "❌ Failed to deserialize settings, using defaults");
                return null;
            }

            var settings = new AppSettings
            {
                Region = settingsData.Region ?? string.Empty,
                SpeechLanguage = settingsData.SpeechLanguage ?? SupportedLanguages.SpeechRecognitionLanguages[0],
                SampleRate = SupportedOrDefault(settingsData.SampleRate, AudioConstants.SupportedSampleRates,
                    AudioConstants.DefaultSampleRate, "sample rate"),
                BitsPerSample = SupportedOrDefault(settingsData.BitsPerSample, AudioConstants.SupportedBitsPerSample,
                    AudioConstants.DefaultBitsPerSample, "bits per sample"),
                Channels = SupportedOrDefault(settingsData.Channels, AudioConstants.SupportedChannels,
                    AudioConstants.DefaultChannels, "channel count"),
                OutputDirectory = settingsData.OutputDirectory ?? string.Empty,
                MicrophoneDeviceName = settingsData.MicrophoneDeviceName ?? string.Empty,
                MicrophoneStandby = ParseStandbyMode(settingsData),
                Key = DecryptKey(settingsData.EncryptedKey)
            };

            _logger.Log(
                $"✅ Settings loaded from {_settingsFilePath} - Region: '{settings.Region}', KeyConfigured: {!string.IsNullOrEmpty(settings.Key)}");
            return settings;
        }
        catch (JsonException ex)
        {
            _logger.Log(LogLevel.Warning, $"❌ JSON error loading Azure Speech Service settings: {ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            _logger.Log(LogLevel.Warning, $"❌ IO error loading Azure Speech Service settings: {ex.Message}");
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log(LogLevel.Warning, $"❌ Access denied loading Azure Speech Service settings: {ex.Message}");
            return null;
        }
    }

    private string DecryptKey(string? encryptedKey)
    {
        if (string.IsNullOrEmpty(encryptedKey))
        {
            _logger.Log(LogLevel.Debug, "No encrypted Azure Speech Service key found in settings");
            return string.Empty;
        }

        try
        {
            var decryptedBytes = DecryptData(Convert.FromBase64String(encryptedKey));
            return Encoding.UTF8.GetString(decryptedBytes);
        }
        catch (CryptographicException ex)
        {
            _logger.Log(LogLevel.Warning, $"❌ Failed to decrypt Azure Speech Service key: {ex.Message}");
            return string.Empty;
        }
        catch (FormatException ex)
        {
            _logger.Log(LogLevel.Warning, $"❌ Invalid encrypted key format: {ex.Message}");
            return string.Empty;
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _logger.Log(LogLevel.Debug,
                $"Saving settings to {_settingsFilePath} - Region: '{settings.Region}', KeyProvided: {!string.IsNullOrEmpty(settings.Key)}");

            var settingsDirectory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(settingsDirectory) && !Directory.Exists(settingsDirectory))
            {
                Directory.CreateDirectory(settingsDirectory);
                _logger.Log($"📁 Created settings directory: {settingsDirectory}");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var settingsData = new SettingsData
            {
                Region = settings.Region ?? string.Empty,
                SpeechLanguage = settings.SpeechLanguage ?? SupportedLanguages.SpeechRecognitionLanguages[0],
                SampleRate = settings.SampleRate,
                BitsPerSample = settings.BitsPerSample,
                Channels = settings.Channels,
                OutputDirectory = settings.OutputDirectory ?? string.Empty,
                MicrophoneDeviceName = settings.MicrophoneDeviceName ?? string.Empty,
                MicrophoneStandby = settings.MicrophoneStandby.ToString(),
                EncryptedKey = string.Empty
            };

            if (!string.IsNullOrEmpty(settings.Key))
            {
                try
                {
                    settingsData.EncryptedKey = Convert.ToBase64String(EncryptData(Encoding.UTF8.GetBytes(settings.Key)));
                }
                catch (CryptographicException ex)
                {
                    _logger.Log(LogLevel.Error, $"❌ Failed to encrypt Azure Speech Service key: {ex.Message}");
                    throw new InvalidOperationException("Failed to encrypt Azure Speech Service credentials", ex);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            var json = JsonSerializer.Serialize(settingsData, JsonWriteOptions);
            await File.WriteAllTextAsync(_settingsFilePath, json, cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(settings.OutputDirectory) && !Directory.Exists(settings.OutputDirectory))
            {
                Directory.CreateDirectory(settings.OutputDirectory);
                _logger.Log($"📁 Created output directory: {settings.OutputDirectory}");
            }

            lock (_cacheGate)
            {
                _cachedLoad = Task.FromResult<AppSettings?>(settings with { });
            }

            _logger.Log($"✅ Settings saved to {_settingsFilePath}");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Settings saving was cancelled");
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Log($"❌ Error saving Azure Speech Service settings: {ex.Message}");
            throw;
        }
    }

    public async Task ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Log("🔄 Resetting Azure Speech Service settings to defaults");
            var defaultSettings = CreateDefaultSettings();
            await SaveSettingsAsync(defaultSettings, cancellationToken).ConfigureAwait(false);
            _logger.Log("✅ Azure Speech Service settings reset to defaults");
        }
        catch (OperationCanceledException)
        {
            _logger.Log("Settings reset was cancelled");
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.Log($"❌ Error resetting Azure Speech Service settings: {ex.Message}");
            throw;
        }
    }

    private byte[] EncryptData(byte[] data)
    {
        return ProtectedData.Protect(data, _entropy, DataProtectionScope.CurrentUser);
    }

    private byte[] DecryptData(byte[] encryptedData)
    {
        return ProtectedData.Unprotect(encryptedData, _entropy, DataProtectionScope.CurrentUser);
    }

    /// <summary>
    /// Older versions let users pick formats the Speech SDK push stream rejects (44.1/48 kHz, 8/24/32-bit, stereo),
    /// which made recognition fail silently. Such stored values fall back to the default format.
    /// </summary>
    private int SupportedOrDefault(int value, IReadOnlyList<int> supported, int defaultValue, string name)
    {
        if (supported.Contains(value))
        {
            return value;
        }

        _logger.Log($"⚠️ Unsupported {name} {value.ToString(CultureInfo.InvariantCulture)} in settings, " +
                    $"using {defaultValue.ToString(CultureInfo.InvariantCulture)}");
        return defaultValue;
    }

    /// <summary>
    /// Newer files store the mode by name. Files from the check-box version only have keepMicrophoneReady:
    /// true means the user opted in (Always); false or missing becomes Automatic. Unknown names fall back to Automatic.
    /// </summary>
    private static MicrophoneStandbyMode ParseStandbyMode(SettingsData data)
    {
        if (Enum.TryParse<MicrophoneStandbyMode>(data.MicrophoneStandby, ignoreCase: true, out var mode) &&
            Enum.IsDefined(mode))
        {
            return mode;
        }

        return data.KeepMicrophoneReady == true ? MicrophoneStandbyMode.Always : MicrophoneStandbyMode.Automatic;
    }

    private static AppSettings CreateDefaultSettings()
    {
        return new AppSettings
        {
            Region = string.Empty,
            Key = string.Empty,
            SpeechLanguage = SupportedLanguages.SpeechRecognitionLanguages[0],
            SampleRate = AudioConstants.DefaultSampleRate,
            BitsPerSample = AudioConstants.DefaultBitsPerSample,
            Channels = AudioConstants.DefaultChannels,
            OutputDirectory = PathConstants.DefaultOutputDirectory
        };
    }

    private sealed class SettingsData
    {
        public string Region { get; set; } = string.Empty;
        public string EncryptedKey { get; set; } = string.Empty;
        public string SpeechLanguage { get; set; } = string.Empty;
        public int SampleRate { get; set; }
        public int BitsPerSample { get; set; }
        public int Channels { get; set; }
        public string OutputDirectory { get; set; } = string.Empty;
        public string? MicrophoneDeviceName { get; set; }
        public string? MicrophoneStandby { get; set; }

        /// <summary>Legacy "Keep microphone ready" check box; read for migration, never written.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? KeepMicrophoneReady { get; set; }
    }
}
