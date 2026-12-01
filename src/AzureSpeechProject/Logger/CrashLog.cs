using System.Diagnostics;
using System.Globalization;
using AzureSpeechProject.Constants;

namespace AzureSpeechProject.Logger;

/// <summary>
/// Writes fatal or unhandled exceptions to a separate file in <see cref="PathConstants.LocalLogsDirectory"/>.
/// Works without DI, so it is usable before the container exists and while the app is going down.
/// </summary>
internal static class CrashLog
{
    public static string? Write(string source, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var now = DateTime.Now;
        try
        {
            Directory.CreateDirectory(PathConstants.LocalLogsDirectory);
            var path = Path.Combine(PathConstants.LocalLogsDirectory,
                $"crash_{now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture)}.log");

            File.WriteAllText(path,
                $"[{now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] {source}{Environment.NewLine}{exception}{Environment.NewLine}");
            return path;
        }
        catch (IOException ioException)
        {
            Trace.WriteLine($"Could not write crash log: {ioException.Message}{Environment.NewLine}{exception}");
            return null;
        }
        catch (UnauthorizedAccessException accessException)
        {
            Trace.WriteLine($"Could not write crash log: {accessException.Message}{Environment.NewLine}{exception}");
            return null;
        }
    }
}
