using System.Net.NetworkInformation;
using AzureSpeechProject.Constants;
using AzureSpeechProject.Interfaces;
using AzureSpeechProject.Logger;

namespace AzureSpeechProject.Services;

/// <summary>
/// Checks whether the Azure Speech endpoint for the configured region is reachable over HTTPS. Any HTTP response,
/// even 401/404, proves DNS, TLS and routing work; ICMP ping is often blocked on corporate networks and gave false
/// "no internet" results. Registered as a typed <see cref="HttpClient"/> client via IHttpClientFactory.
/// </summary>
internal sealed class NetworkStatusService(HttpClient httpClient, ISettingsService settingsService, ILogger logger)
    : INetworkStatusService
{
    private const int MaxRegionLength = 64;

    public bool IsNetworkConnected()
    {
        var isConnected = NetworkInterface.GetIsNetworkAvailable();
        logger.Log(LogLevel.Debug, $"Network connection check: {isConnected}");
        return isConnected;
    }

    public async Task<bool> IsInternetAvailableAsync(CancellationToken cancellationToken = default)
    {
        var settings = await settingsService.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);

        if (!IsValidRegion(settings.Region))
        {
            logger.Log(LogLevel.Debug, "No valid Azure region configured, falling back to the network adapter state");
            return IsNetworkConnected();
        }

        var endpoint = new Uri($"https://{settings.Region}.api.cognitive.microsoft.com/");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeoutConstants.ConnectivityCheckTimeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, endpoint);
            using var response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            logger.Log(LogLevel.Debug, $"Azure endpoint {endpoint.Host} reachable (HTTP {(int)response.StatusCode})");
            return true;
        }
        catch (HttpRequestException ex)
        {
            logger.Log(LogLevel.Warning, $"Azure endpoint {endpoint.Host} unreachable: {ex.Message}");
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.Log(LogLevel.Warning, $"Azure endpoint {endpoint.Host} did not answer within the timeout");
            return false;
        }
    }

    /// <summary>
    /// The region comes from user input and becomes part of a host name, so only plain Azure region names
    /// (ASCII letters and digits, e.g. "westeurope") are accepted.
    /// </summary>
    private static bool IsValidRegion(string? region) =>
        !string.IsNullOrEmpty(region) &&
        region.Length <= MaxRegionLength &&
        region.All(char.IsAsciiLetterOrDigit);
}
