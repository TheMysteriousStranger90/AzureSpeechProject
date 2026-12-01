namespace AzureSpeechProject.Constants;

internal static class NetworkConstants
{
#pragma warning disable S1313 // Public DNS anycast address used only as an ICMP reachability probe, not a service endpoint; replaced by an HTTPS region check in plan stage 6.
    public const string ConnectivityTestHost = "8.8.8.8";
#pragma warning restore S1313
}
