using System.Runtime.InteropServices;

namespace AzureSpeechProject.Services;

/// <summary>
/// Keeps one app instance per user session. The mutex lives in the session-local namespace, so other users
/// signed in to the same machine can run their own instance.
/// </summary>
internal sealed partial class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\AzioSpeech_SingleInstance_Mutex";
    private const string MainWindowTitle = "AzioSpeech Recognition and Translation";

    private Mutex? _mutex;
    private bool _hasHandle;

    public bool TryAcquire()
    {
        _mutex = new Mutex(false, MutexName, out _);

        try
        {
            _hasHandle = _mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner crashed without releasing the mutex; ownership passes to us.
            _hasHandle = true;
        }

        return _hasHandle;
    }

    public static void BringExistingInstanceToFront()
    {
        var handle = NativeMethods.FindWindow(null, MainWindowTitle);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        if (NativeMethods.IsIconic(handle))
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
        }

        NativeMethods.SetForegroundWindow(handle);
    }

    public void Dispose()
    {
        if (_mutex == null)
        {
            return;
        }

        if (_hasHandle)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _mutex = null;
    }

    private static partial class NativeMethods
    {
        public const int SwRestore = 9;

        [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
        public static partial IntPtr FindWindow(string? lpClassName, string lpWindowName);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetForegroundWindow(IntPtr hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool IsIconic(IntPtr hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);
    }
}
