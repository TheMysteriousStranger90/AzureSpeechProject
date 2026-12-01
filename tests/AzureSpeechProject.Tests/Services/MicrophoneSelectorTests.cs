using AzureSpeechProject.Services;

namespace AzureSpeechProject.Tests.Services;

public sealed class MicrophoneSelectorTests
{
    private static readonly string[] Devices = ["Microphone Array (Realtek(R) Au", "Headset Microphone (USB Audio)"];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_NoPreferredDevice_ReturnsSystemDefault(string? preferred)
    {
        // Arrange / Act
        var deviceNumber = MicrophoneSelector.Resolve(preferred, Devices);

        // Assert
        Assert.Equal(MicrophoneSelector.SystemDefaultDeviceNumber, deviceNumber);
    }

    [Fact]
    public void Resolve_PreferredDeviceConnected_ReturnsItsDeviceNumber()
    {
        // Arrange / Act
        var deviceNumber = MicrophoneSelector.Resolve("Headset Microphone (USB Audio)", Devices);

        // Assert
        Assert.Equal(1, deviceNumber);
    }

    [Fact]
    public void Resolve_PreferredDeviceDisconnected_ReturnsSystemDefault()
    {
        // Arrange / Act
        var deviceNumber = MicrophoneSelector.Resolve("Bluetooth Headset", Devices);

        // Assert
        Assert.Equal(MicrophoneSelector.SystemDefaultDeviceNumber, deviceNumber);
    }
}
