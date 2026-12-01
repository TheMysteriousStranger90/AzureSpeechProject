using AzureSpeechProject.Services;
using AzureSpeechProject.Tests.TestDoubles;
using Microsoft.Win32;

namespace AzureSpeechProject.Tests.Services;

public sealed class MicrophonePermissionServiceTests : IDisposable
{
    private const string TestRootKeyPath = @"Software\AzioSpeechTests";

    private readonly string _consentKeyPath = $@"{TestRootKeyPath}\{Guid.NewGuid():N}\microphone";

    [Fact]
    public async Task CheckMicrophonePermissionAsync_WhenMicrophoneAccessDeniedForUser_ReturnsFalse()
    {
        // Arrange
        WriteConsent(value: "Deny", nonPackagedValue: "Allow");
        var service = CreateService();

        // Act
        var allowed = await service.CheckMicrophonePermissionAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public async Task CheckMicrophonePermissionAsync_WhenDesktopAppsDenied_ReturnsFalse()
    {
        // Arrange
        WriteConsent(value: "Allow", nonPackagedValue: "Deny");
        var service = CreateService();

        // Act
        var allowed = await service.CheckMicrophonePermissionAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(allowed);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_consentKeyPath[.._consentKeyPath.LastIndexOf('\\')], throwOnMissingSubKey: false);

        using var root = Registry.CurrentUser.OpenSubKey(TestRootKeyPath);
        if (root is { SubKeyCount: 0 })
        {
            Registry.CurrentUser.DeleteSubKey(TestRootKeyPath, throwOnMissingSubKey: false);
        }
    }

    private MicrophonePermissionService CreateService() => new(new RecordingLogger(), _consentKeyPath);

    private void WriteConsent(string value, string nonPackagedValue)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_consentKeyPath);
        key.SetValue("Value", value);
        using var nonPackaged = key.CreateSubKey("NonPackaged");
        nonPackaged.SetValue("Value", nonPackagedValue);
    }
}
