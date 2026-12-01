using System.Net;
using AzureSpeechProject.Models;
using AzureSpeechProject.Services;
using AzureSpeechProject.Tests.TestDoubles;

namespace AzureSpeechProject.Tests.Services;

public sealed class NetworkStatusServiceTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task IsInternetAvailableAsync_WhenRegionEndpointAnswersAnyStatus_ReturnsTrue()
    {
        // Arrange
        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var service = await CreateServiceAsync(handler, region: "westeurope");

        // Act
        var available = await service.IsInternetAvailableAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(available);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Head, request.Method);
        Assert.Equal(new Uri("https://westeurope.api.cognitive.microsoft.com/"), request.RequestUri);
    }

    [Fact]
    public async Task IsInternetAvailableAsync_WhenRequestFails_ReturnsFalse()
    {
        // Arrange
        using var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("No route to host"));
        var service = await CreateServiceAsync(handler, region: "westeurope");

        // Act
        var available = await service.IsInternetAvailableAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(available);
    }

    [Fact]
    public async Task IsInternetAvailableAsync_WhenRequestTimesOut_ReturnsFalse()
    {
        // Arrange
        using var handler = new StubHttpMessageHandler(_ => throw new TaskCanceledException("Timed out"));
        var service = await CreateServiceAsync(handler, region: "westeurope");

        // Act
        var available = await service.IsInternetAvailableAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(available);
    }

    [Theory]
    [InlineData("")]
    [InlineData("evil.example.com/x")]
    [InlineData("west europe")]
    public async Task IsInternetAvailableAsync_WithMissingOrInvalidRegion_SendsNoRequest(string region)
    {
        // Arrange
        using var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var service = await CreateServiceAsync(handler, region);

        // Act
        await service.IsInternetAvailableAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(handler.Requests);
    }

    public void Dispose() => _directory.Dispose();

    private async Task<NetworkStatusService> CreateServiceAsync(HttpMessageHandler handler, string region)
    {
        var settingsService = new SettingsService(_logger, _directory.Path);
        await settingsService.SaveSettingsAsync(new AppSettings { Region = region }, TestContext.Current.CancellationToken);

#pragma warning disable CA2000 // HttpClient is owned by the service under test, like a typed client from IHttpClientFactory; the handler is disposed by the test.
        return new NetworkStatusService(new HttpClient(handler, disposeHandler: false), settingsService, _logger);
#pragma warning restore CA2000
    }
}
