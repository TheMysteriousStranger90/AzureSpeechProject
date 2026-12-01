namespace AzureSpeechProject.Constants;

internal static class TimeoutConstants
{
    public static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ConnectivityCheckTimeout = TimeSpan.FromSeconds(3);
}
