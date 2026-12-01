using System.Diagnostics;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;
using Microsoft.Win32;
using NAudio.Wave;

namespace AzureSpeechProject.Services;

/// <summary>
/// Checks microphone availability without recording: the Windows privacy switches
/// (Settings → Privacy &amp; security → Microphone) and the number of capture devices. Opening a real recording
/// for the check lit up the Windows "microphone in use" indicator at every start and delayed startup.
/// </summary>
internal sealed class MicrophonePermissionService : IMicrophonePermissionService
{
    private const string DefaultConsentKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    private const string DeniedValue = "Deny";

    private readonly ILogger _logger;
    private readonly string _consentKeyPath;

    public MicrophonePermissionService(ILogger logger)
        : this(logger, DefaultConsentKeyPath)
    {
    }

    /// <summary>Reads the consent switches from <paramref name="consentKeyPath"/> under HKCU (used by tests).</summary>
    internal MicrophonePermissionService(ILogger logger, string consentKeyPath)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentException.ThrowIfNullOrWhiteSpace(consentKeyPath);
        _consentKeyPath = consentKeyPath;
    }

    public Task<bool> CheckMicrophonePermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (IsDeniedByPrivacySettings())
        {
            return Task.FromResult(false);
        }

        var deviceCount = WaveInEvent.DeviceCount;
        _logger.Log(LogLevel.Debug, $"Found {deviceCount} audio input device(s)");

        if (deviceCount == 0)
        {
            _logger.Log(LogLevel.Warning, "No microphone devices found");
            return Task.FromResult(false);
        }

        return Task.FromResult(true);
    }

    public Task OpenPrivacySettingsAsync()
    {
        try
        {
            _logger.Log("Opening Windows Microphone Privacy Settings...");
#pragma warning disable S4036 // "ms-settings:" is a URI protocol handler resolved by the shell, not an executable looked up via PATH, so PATH hijacking does not apply.
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:privacy-microphone",
                UseShellExecute = true
            });
#pragma warning restore S4036
        }
        catch (InvalidOperationException ex)
        {
            _logger.Log(LogLevel.Warning, $"Failed to open privacy settings: {ex.Message}");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _logger.Log(LogLevel.Warning, $"Win32 error opening privacy settings: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// "Microphone access" (Value) is the per-user master switch; "Let desktop apps access your microphone"
    /// (NonPackaged\Value) covers unpackaged Win32 apps like this one. A missing key means the default (allowed).
    /// </summary>
    private bool IsDeniedByPrivacySettings()
    {
        try
        {
            using var consent = Registry.CurrentUser.OpenSubKey(_consentKeyPath);
            if (consent is null)
            {
                return false;
            }

            if (string.Equals(consent.GetValue("Value") as string, DeniedValue, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Log(LogLevel.Warning, "Microphone access is turned off in Windows privacy settings");
                return true;
            }

            using var nonPackaged = consent.OpenSubKey("NonPackaged");
            if (string.Equals(nonPackaged?.GetValue("Value") as string, DeniedValue, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Log(LogLevel.Warning, "Desktop apps are not allowed to use the microphone in Windows privacy settings");
                return true;
            }

            return false;
        }
        catch (System.Security.SecurityException ex)
        {
            _logger.Log(LogLevel.Warning, $"Cannot read microphone privacy settings: {ex.Message}");
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Log(LogLevel.Warning, $"Cannot read microphone privacy settings: {ex.Message}");
            return false;
        }
    }
}
