using AzureSpeechProject.Models;
using AzureSpeechProject.Services;

namespace AzureSpeechProject.Tests.Services;

public sealed class MicrophoneStandbyPolicyTests
{
    [Theory]
    [InlineData("BTHHFENUM", true)]   // Bluetooth Hands-Free headset microphone
    [InlineData("BTHENUM", true)]     // Bluetooth classic
    [InlineData("BTHLEDEVICE", true)] // Bluetooth LE Audio
    [InlineData("bthhfenum", true)]
    [InlineData("USB", false)]
    [InlineData("HDAUDIO", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsBluetoothEnumerator_ForEnumeratorName_DetectsBluetoothBus(string? enumeratorName, bool expected)
    {
        // Arrange / Act
        var isBluetooth = MicrophoneStandbyPolicy.IsBluetoothEnumerator(enumeratorName);

        // Assert
        Assert.Equal(expected, isBluetooth);
    }

    [Theory]
    [InlineData(nameof(MicrophoneStandbyMode.Automatic), true, true)]
    [InlineData(nameof(MicrophoneStandbyMode.Automatic), false, false)]
    [InlineData(nameof(MicrophoneStandbyMode.Always), false, true)]
    [InlineData(nameof(MicrophoneStandbyMode.Always), true, true)]
    [InlineData(nameof(MicrophoneStandbyMode.Never), true, false)]
    [InlineData(nameof(MicrophoneStandbyMode.Never), false, false)]
    public void ShouldKeepReady_ForModeAndDevice_KeepsBluetoothReadyAutomatically(
        string modeName, bool isBluetooth, bool expected)
    {
        // Arrange
        var mode = Enum.Parse<MicrophoneStandbyMode>(modeName);

        // Act
        var keepReady = MicrophoneStandbyPolicy.ShouldKeepReady(mode, isBluetooth);

        // Assert
        Assert.Equal(expected, keepReady);
    }

    [Fact]
    public void FindEndpoint_WinMmNameTruncatedTo31Chars_MatchesFullCoreAudioName()
    {
        // Arrange: WinMM cuts product names to 31 characters; Core Audio reports the full friendly name.
        string[] endpoints = ["Набор микрофонов (Realtek(R) Audio)", "Микрофон гарнитуры (Xbox Wireless Headset)"];

        // Act
        var index = MicrophoneStandbyPolicy.FindEndpoint("Микрофон гарнитуры (Xbox Wirele", endpoints);

        // Assert
        Assert.Equal(1, index);
    }

    [Fact]
    public void FindEndpoint_UnknownDevice_ReturnsMinusOne()
    {
        // Arrange
        string[] endpoints = ["Набор микрофонов (Realtek(R) Audio)"];

        // Act
        var index = MicrophoneStandbyPolicy.FindEndpoint("USB Microphone", endpoints);

        // Assert
        Assert.Equal(-1, index);
    }
}
