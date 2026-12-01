# AzioSpeech (AzureSpeechProject) — Desktop App

## Project Context

AzioSpeech is a .NET 10 desktop application built with **Avalonia** using MVVM (**ReactiveUI**). It does real-time speech recognition and translation using Azure Speech Services: it captures microphone audio, streams it to Azure, and saves transcripts in several formats. **Target platform: Windows only** (win-x64). View models hold behavior and state. Views are thin AXAML bound to them.

## Tech Stack

- **.NET 10** / C# 14 (pinned by `global.json`, SDK 10.0.100 with `latestMinor` roll-forward)
- **Avalonia 11.3**: Fluent theme, Inter font, compiled bindings by default (`AvaloniaUseCompiledBindingsByDefault`)
- **ReactiveUI 23 via ReactiveUI.Avalonia 11.4 + ReactiveUI.SourceGenerators**: `ReactiveObject`, `[Reactive]` partial properties, `ReactiveCommand`, `IActivatableViewModel` / `WhenActivated`. ReactiveUI.Fody and Avalonia.ReactiveUI are gone. Don't reintroduce them.
- **Microsoft.Extensions.DependencyInjection**: plain `ServiceCollection`, not the Generic Host. Registrations live in `Extensions/ServiceCollectionExtensions.cs`.
- **Microsoft.CognitiveServices.Speech**: recognition and translation
- **NAudio**: microphone capture (Windows-only)
- **System.Security.Cryptography.ProtectedData**: DPAPI encryption of settings and secrets at rest
- **Custom logger**: `AzureSpeechProject.Logger.ILogger` / `FileLogger`, not `Microsoft.Extensions.Logging`.
  - `Log(LogLevel, string)` takes a level; `Log(string)` means Info. Minimum level is Debug in Debug builds and Info in Release.
  - `FileLogger` only enqueues into a `Channel`, and a background task appends to `%LOCALAPPDATA%\AzioSpeech\Logs\azure_speech_yyyyMMdd.log`.
  - Crashes go to `crash_*.log` in the same folder via `CrashLog`.
  - Never log recognized text, the key or per-audio-chunk messages. Chatty diagnostics go to `LogLevel.Debug`.
- **HTTP**: `IHttpClientFactory` (Microsoft.Extensions.Http) with typed clients. `NetworkStatusService` checks reachability with an HTTPS `HEAD` to `https://{region}.api.cognitive.microsoft.com/`; the region is validated first.
- **Settings cache**: `SettingsService.LoadSettingsAsync` reads and decrypts once, then returns copies of the cached `AppSettings` record (`with { }`). `SaveSettingsAsync` replaces the cache. Loading never writes to disk.
- **Publishing**: self-contained single-file win-x64, ReadyToRun (composite), **no trimming / no Native AOT**, MSIX via `CreateMSIX.ps1`
- **Testing**: `tests/AzureSpeechProject.Tests`, xUnit v3 on **Microsoft.Testing.Platform** (opted in via `global.json` → `test.runner`). It sees the app's internals through `InternalsVisibleTo`.
  - Use real implementations plus small fakes from `TestDoubles/`: `RecordingLogger`, `TempDirectory`, and `StubHttpMessageHandler` for the HTTP boundary.
  - Use `FakeTimeProvider` (Microsoft.Extensions.TimeProvider.Testing) for time.
  - Services that touch the file system get an `internal` constructor that takes a directory (see `SettingsService`).
  - Pass `TestContext.Current.CancellationToken` to async calls.
  - Public test methods can't take `internal` types as theory parameters, so pass enum names and `Enum.Parse` them.
  - `tests/.editorconfig` disables CA1707 for `Method_Scenario_Expected` names.

## Build Settings (Directory.Build.props)

- `Nullable`, `ImplicitUsings`, `Features=strict`
- `AnalysisMode=All`, `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`, plus **SonarAnalyzer.CSharp**. Any analyzer warning fails the build, so fix the cause. Never suppress a warning without a justification comment.
- **Central Package Management** (`Directory.Packages.props`, transitive pinning on). `.csproj` files carry no `Version=`.

## Architecture

```
AzureSpeechProject.slnx          # solution; Directory.Build.props / Directory.Packages.props / global.json at root
src/
  AzureSpeechProject/            # single app project (AssemblyName: AzioSpeech)
    Constants/                   # static constant classes (audio, paths, timeouts, languages...)
    Converters/                  # Avalonia IValueConverter / IMultiValueConverter
    Extensions/                  # ServiceCollectionExtensions: AddCommonServices / ViewModels / Windows
    Interfaces/                  # service abstractions (ISettingsService, INetworkStatusService...)
    Logger/                      # custom ILogger + FileLogger
    Models/                      # settings, transcription models; Models/Events/ for EventArgs
    Services/                    # audio capture, transcription, translation, settings, files, single-instance
    ViewModels/                  # MainWindowViewModel (shell), TranscriptionViewModel, SettingsViewModel
    Views/                       # MainWindow, TranscriptionView, SettingsView (.axaml + thin .axaml.cs)
    Styles/                      # Styles.axaml
    App.axaml(.cs)               # receives the ServiceProvider; creates MainWindow
    Program.cs                   # BuildAvaloniaApp, DI container, single-instance check
    ViewLocator.cs
tests/
  AzureSpeechProject.Tests/      # xUnit v3 (MTP): Logger/, Models/, Services/, TestDoubles/
```

DI lifetimes: core and speech services are **singletons**, and view models and `MainWindow` are **transient**. Check `get_di_registrations` before adding a service, and watch for captive dependencies.

### View Model Convention (ReactiveUI)

```csharp
using System.Reactive.Disposables.Fluent; // DisposeWith
using ReactiveUI;
using ReactiveUI.SourceGenerators;         // [Reactive]

internal sealed partial class ExampleViewModel : ReactiveObject, IActivatableViewModel, IDisposable
{
    private readonly ILogger _logger;
    private readonly ISettingsService _settingsService;

    public ViewModelActivator Activator { get; } = new();

    [Reactive] public partial string StatusMessage { get; set; } = string.Empty;
    [Reactive] public partial bool IsBusy { get; private set; }

    public ReactiveCommand<Unit, Unit> SaveCommand { get; }

    public ExampleViewModel(ILogger logger, ISettingsService settingsService)
    {
        _logger = logger;
        _settingsService = settingsService;

        var canSave = this.WhenAnyValue(x => x.IsBusy, busy => !busy);
        SaveCommand = ReactiveCommand.CreateFromTask(SaveAsync, canSave);

        this.WhenActivated(disposables =>
        {
            SaveCommand.ThrownExceptions
                .Subscribe(ex => _logger.Log($"Save failed: {ex.Message}"))
                .DisposeWith(disposables);
        });
    }

    private async Task SaveAsync(CancellationToken ct) { /* ... */ }

    public void Dispose() { /* dispose subscriptions / CTS */ }
}
```

- Properties are `[Reactive] public partial T Name { get; set; }`, generated by ReactiveUI.SourceGenerators. The class must be `partial`, and C# 14 allows initializers. Don't hand-write `RaiseAndSetIfChanged` unless the setter needs logic.
- Derived read-only properties: hand-written `ObservableAsPropertyHelper<T>` + `ToProperty`. The generator's `[ObservableAsProperty]` needs the separate ReactiveUI.Binding package, which we don't use.
- Commands use `ReactiveCommand.CreateFromTask` with a `CancellationToken`. Subscribe to `ThrownExceptions` so a failure doesn't crash the app.
- Create subscriptions inside `WhenActivated` and attach them with `DisposeWith` (namespace `System.Reactive.Disposables.Fluent`).
- Marshal results from background threads (Speech SDK events, NAudio callbacks, timers) to the UI thread with `ObserveOn(RxSchedulers.MainThreadScheduler)` (`RxApp` no longer exists in ReactiveUI 23) or `Dispatcher.UIThread`. Do that at the edge, never deep in services.
- ReactiveUI is initialized in `Program.BuildAvaloniaApp` via `.UseReactiveUI(_ => { })` (namespace `ReactiveUI.Avalonia`). In AXAML use `xmlns:rxui="using:ReactiveUI.Avalonia"`.

## Coding Standards

- **File-scoped namespaces**, one type per file, `sealed` and `internal` by default
- **Existing classes** use explicit constructors with `_camelCase` readonly fields. Keep that style when editing them, and don't churn working code just to switch to primary constructors. New, simple services may use primary constructors.
- **C# 14**: collection expressions, records for DTOs and messages, switch expressions and patterns
- **Async all the way**: `Async` suffix, pass a `CancellationToken`, never `.Result` / `.Wait()`, never `async void` outside Avalonia event handlers
- **View models are UI-agnostic** where practical: no `Window`, brushes or `MessageBox`. Window chrome commands in `MainWindowViewModel` are the existing exception.
- **Code-behind** holds `InitializeComponent` plus view-only concerns: no service calls, no business logic
- **Compiled bindings**: set `x:DataType` on every view and `DataTemplate`
- **Secrets** (Azure Speech key and region) are DPAPI-encrypted through `SettingsService`. Never log, hard-code or commit them.
- **Windows-only APIs** are fine (the app targets Windows only). Keep the `[SupportedOSPlatform("windows")]` annotations that the analyzers require.
- **`TimeProvider`** for new time-dependent code. Avoid `DateTime.Now` in testable logic.

## Skills

Load these dotnet-agent-kit skills for context:

- `desktop-mvvm`: MVVM, threading, navigation (its `references/avalonia.md` covers Avalonia). Map its CommunityToolkit examples to the ReactiveUI equivalents.
- `modern-csharp`: C# 14 language features and idioms
- `dependency-injection`: service lifetimes and registration
- `configuration`: settings and secrets
- `testing`: xUnit v3 patterns, `FakeTimeProvider`
- `ci-cd`: `.github/workflows/dotnet-desktop.yml`

## MCP Tools

- **Before modifying a view model or service**: `find_symbol` / `get_file_outline`
- **To audit lifetimes**: `get_di_registrations`
- **To check for errors**: `get_diagnostics`, which includes analyzer and Sonar warnings (these are errors in this repo)
- **XAML/AXAML**: read the files directly, because Roslyn does not index markup

## Commands

```bash
# Build / test
dotnet build AzureSpeechProject.slnx
dotnet test --solution AzureSpeechProject.slnx    # MTP; add --report-xunit-trx for a TRX report

# Run
dotnet run --project src/AzureSpeechProject

# Publish (self-contained single-file win-x64, ReadyToRun)
dotnet publish src/AzureSpeechProject -c Release -r win-x64

# Format check (CI enforces this)
dotnet format AzureSpeechProject.slnx --verify-no-changes
```

## Workflow

- **Branches**: work on `develop`; PRs target `master`
- **Plan first** for any non-trivial task (3+ steps or design decisions)
- **View model first**: write (and, once the test project exists, test) the view model before building the view
- **Verify before done**: `dotnet build` with zero warnings, `dotnet format --verify-no-changes`, `dotnet test`
- **Conventional commits**: `feat:`, `fix:`, `refactor:`, `chore:`, `docs:`, `test:`

## Anti-patterns

Do NOT generate code that:

- Puts business logic or service calls in code-behind event handlers
- Uses `async void` commands, `.Result` or `.Wait()` on the UI thread
- Updates bound properties or collections from Speech SDK / NAudio callback threads without marshalling to the UI thread
- Leaves `ReactiveCommand.ThrownExceptions` unobserved, or creates subscriptions outside `WhenActivated` that are never disposed
- Resolves services through a static service locator inside view models instead of injecting them
- Logs or persists the Azure Speech key in plain text
- Adds a package `Version=` in a `.csproj`, or writes package versions from memory
- Suppresses analyzer warnings without a justification comment
- Mixes in CommunityToolkit.Mvvm: this project standardizes on ReactiveUI
