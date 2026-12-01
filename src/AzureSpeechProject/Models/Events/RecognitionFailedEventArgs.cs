namespace AzureSpeechProject.Models.Events;

/// <summary>
/// Raised when the Azure Speech service cancels recognition with an error (bad key or region, quota, network).
/// <see cref="ErrorCode"/> is the SDK's <c>CancellationErrorCode</c> name, so view models stay free of SDK types.
/// </summary>
internal sealed class RecognitionFailedEventArgs(string source, string errorCode, string errorDetails) : EventArgs
{
    public string Source { get; } = source;
    public string ErrorCode { get; } = errorCode;
    public string ErrorDetails { get; } = errorDetails;
}
