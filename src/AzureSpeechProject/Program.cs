using System.Reactive;
using Avalonia;
using ReactiveUI.Avalonia;
using AzureSpeechProject.Extensions;
using AzureSpeechProject.Logger;
using AzureSpeechProject.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AzureSpeechProject;

internal static class Program
{
    private const int FatalErrorExitCode = -1;

    private static SingleInstanceService? _singleInstance;
    private static ServiceProvider? _serviceProvider;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _singleInstance = new SingleInstanceService();

        if (!_singleInstance.TryAcquire())
        {
            SingleInstanceService.BringExistingInstanceToFront();
            _singleInstance.Dispose();
            return 1;
        }

        try
        {
            var services = new ServiceCollection();
            ConfigureServices(services);
            _serviceProvider = services.BuildServiceProvider();

            return BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // Outermost boundary: record the failure where the user can find it and exit with an error code.
            ReportFatal("Startup or UI loop failure", ex);
            return FatalErrorExitCode;
        }
        finally
        {
            _serviceProvider?.Dispose();
            _singleInstance.Dispose();
        }
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddCommonServices();

        services.AddCommonViewModels();

        services.AddCommonWindows();
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure(() => new App(_serviceProvider))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUI(rxui =>
                rxui.WithExceptionHandler(Observer.Create<Exception>(OnUnhandledReactiveException)));

    /// <summary>
    /// Replaces ReactiveUI's default handler, which rethrows on the UI thread and kills the app when an observable
    /// or command has no error subscriber. The failure is logged and the UI keeps running.
    /// </summary>
    private static void OnUnhandledReactiveException(Exception exception) =>
        ReportFatal("Unhandled ReactiveUI exception", exception);

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            ReportFatal($"Unhandled exception (terminating: {e.IsTerminating})", exception);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _serviceProvider?.GetService<ILogger>()?.Log($"❌ Unobserved task exception: {e.Exception}");
        e.SetObserved();
    }

    private static void ReportFatal(string source, Exception exception)
    {
        var crashLogPath = CrashLog.Write(source, exception);
        _serviceProvider?.GetService<ILogger>()?.Log(
            $"❌ {source}: {exception.GetType().Name} - {exception.Message}. Crash log: {crashLogPath ?? "not written"}");
    }
}
