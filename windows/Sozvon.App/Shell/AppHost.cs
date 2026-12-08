using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Sozvon.App.Calls;
using Sozvon.App.Capsule;
using Sozvon.App.Recording;
using Sozvon.App.Projects;
using Sozvon.App.Settings;
using Sozvon.App.Strings;
using Sozvon.App.Tray;
using Sozvon.App.VoicePrints;
using Sozvon.Core.Assistants;
using Sozvon.Core.Engine;
using Sozvon.Core.Server;
using Sozvon.Core.Settings;

namespace Sozvon.App.Shell;

/// <summary>Owns the app's lifetime: one process, its settings, the tray icon and the main window.</summary>
public sealed class AppHost
{
    private const string InstanceKey = "sozvon-main";
    private static readonly TimeSpan HandoverTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TakeoverTimeout = TimeSpan.FromSeconds(60);
    private static AppHost? _current;

    private readonly SettingsStore _store = new(AppPaths.SettingsFile);
    private readonly EngineSettings _engineSettings;
    private readonly CallRepository _repository = new(() => AppPaths.CallsDir, AppPaths.DataDir);
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly AppLanguage _startupLanguage;
    private readonly TrayViewModel _trayState;
    private readonly TrayController _tray;
    private readonly EngineLayout _layout = AppPaths.Layout;
    private readonly McpServer _mcp;
    private readonly ServerSync _server;

    /// <summary>Kept for the whole run: "once per launch" outlives a closed window.</summary>
    private readonly AssistantChecks _checks;
    private MainWindow? _window;
    private CallsViewModel? _calls;
    private CapsuleWindow? _capsule;
    private RecordingController? _recording;
    private AudioCleanup? _cleanup;
    private PhoneInboxWatcher? _phone;
    private Setup.EngineUpdater? _updater;
    private int _retention;
    private bool _exiting;
    private bool _launchedWhileExiting;
    private DateTime _errorSaid = DateTime.MinValue;

    /// <summary>The running host; null only before <see cref="Start"/> and in the setup process.</summary>
    public static AppHost? Current => _current;

    public RecordingController? Recording => _recording;

    public AppSettings Settings => _store.Settings;

    public EngineSettings EngineSettings => _engineSettings;

    /// <summary>Open at sign-in: the Settings row and the tray menu share it.</summary>
    public SignInSetting SignIn { get; } = new(Environment.ProcessPath!);

    /// <summary>"Relaunch Sozvon" after a change of language: at once when idle, otherwise once the recording and the queue are done.</summary>
    public Relauncher Relaunch { get; }

    /// <summary>The calls folder row of Settings: refused while recording or transcribing, applied at once, as on the Mac.</summary>
    public CallsFolderChanger CallsFolder { get; }

    private AppHost()
    {
        Relaunch = new Relauncher(() => _recording?.IsBusy ?? false, RestartNow);
        _engineSettings = new EngineSettings(_store.Settings, AppPaths.EnvFile);
        _startupLanguage = _store.Settings.Language;
        Loc.Initialize(ResolvesToRussian(_startupLanguage));
        _store.Settings.PropertyChanged += OnSettingChanged;
        _trayState = new TrayViewModel(_repository, _store.Settings, _layout, EngineState);
        _tray = new TrayController(this, _trayState);
        _tray.Start();
        _mcp = new McpServer(_layout, _engineSettings.Options, McpEndpoint());
        CallsFolder = new CallsFolderChanger(AppPaths.SettingsFile, AppPaths.DataDir, AppPaths.DefaultCallsDir, () => AppPaths.CallsDir,
            () => _recording?.IsBusy ?? false, AppPaths.ChangeCallsDir, Loc.L);
        AppPaths.CallsDirChanged += OnCallsDirChanged;
        _checks = new AssistantChecks(_layout, _engineSettings.Options, Loc.L);
        _server = new ServerSync(SavedServer, url => OwnServer.CheckHealthAsync(url), (url, password) => OwnServer.AcceptsAsync(url, password),
            onLine => ServerSyncScript.RunAsync(_layout, _engineSettings.Options(), onLine));
    }

    /// <summary>Starts the shell, or hands over to the running Sozvon and ends this process.</summary>
    public static void Start()
    {
        var key = AppPaths.InstanceKey(InstanceKey);
        var instance = AppInstance.FindOrRegisterForKey(key);
        if (!instance.IsCurrent)
        {
            // The running Sozvon opens its window and this process ends. A Sozvon on its way out (quit a moment ago,
            // still saving a recording) never answers: this process waits for its key to free up and takes its place.
            var handed = Task.Run(async () => await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs()));
            if (handed.Wait(HandoverTimeout))
            {
                Environment.Exit(0);
            }
            instance = WaitForKey(key);
        }
        Application.Current.UnhandledException += OnUnhandledException;
        Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        _current = new AppHost();
        instance.Activated += (_, _) => _current._dispatcher.TryEnqueue(_current.OnActivated);
    }

    /// <summary>Connects the capsule and the recorder to the tray and to the settings that concern them.</summary>
    public void Attach(CapsuleWindow capsule, RecordingController recording)
    {
        _capsule = capsule;
        _recording = recording;
        _trayState.Recording = recording;
        capsule.HideRequested += (_, _) => _store.Settings.FloatingPanel = false;
        capsule.Rendered += (_, _) => ApplyFloatingPanel();
        recording.StateChanged += (_, _) =>
        {
            _tray.Refresh();
            Relaunch.Poll();
            // The call being recorded shows in the list at once, as on the Mac, and stops saying so when it ends.
            _ = _calls?.RefreshAsync();
        };
        recording.CallsChanged += (_, _) =>
        {
            _ = _calls?.RefreshAsync();
            Relaunch.Poll();
        };
        // A finished transcription goes to the own server, if one is set up. The result is said, as on the Mac: a failed
        // run would otherwise leave only a red row, and its reason only in process.log.
        recording.Processor.RunFinished += run => _dispatcher.TryEnqueue(() =>
        {
            if (run.Outcome.IsOk)
            {
                _ = _server.SyncAsync();
            }
            if (RunReport.For(run, Loc.L) is { } notice)
            {
                _tray.Notify(notice.Title, notice.Message);
            }
        });
        recording.RemindToSay = () => _store.Settings.RemindToSay;
        recording.PanelVisible = () => _store.Settings.FloatingPanel;
        recording.SetupNeeded += (_, _) => OpenSetup();
        // CapsuleX is the capsule's centre: its width changes with what it shows.
        capsule.Moved += (_, position) =>
        {
            _store.Settings.CapsuleX = position.X;
            _store.Settings.CapsuleY = position.Y;
        };
        if (_store.Settings is { CapsuleX: { } x, CapsuleY: { } y })
        {
            capsule.MoveToIfOnScreen(x, y);
        }
        recording.Problem += (_, text) => _tray.Notify(text);
        _cleanup = new AudioCleanup(() => AppPaths.CallsDir, _store.Settings,
            dir => recording.Processor.Contains(dir) || (recording.RecordingDirectory is { } live && CallActions.SameFolder(live, dir)));
        _cleanup.Removed += (_, _) => _ = _calls?.RefreshAsync();
        _retention = _store.Settings.AudioRetention;
        _cleanup.Start();
        _phone = new PhoneInboxWatcher(_store.Settings, _layout, _engineSettings, recording);
        _phone.Problem += (_, text) => _tray.Notify(text);
        _phone.Imported += (_, _) => _ = _calls?.RefreshAsync();
        _phone.Start();
        _mcp.Start();
        _updater = new Setup.EngineUpdater(_layout, recording.Processor, _mcp, EngineState);
        _trayState.EngineUpdating = () => _updater.IsRunning;
        _updater.Changed += () => _dispatcher.TryEnqueue(_tray.Refresh);
        _updater.Finished += ok => _dispatcher.TryEnqueue(() =>
        {
            if (!ok)
            {
                _tray.Notify(Loc.L("Не получилось обновить движок"), Loc.L("Подробности в setup.log"));
            }
            _tray.Refresh();
        });
        Updater = new AppUpdater(_store.Settings, () => new Sozvon.Core.Updates.UpdateActivity(
                Recording: recording.IsRecording,
                Processing: recording.Processor.HasWork || _updater?.IsRunning == true,
                InCall: recording.InCall,
                WindowOpen: _window?.AppWindow.IsVisible == true,
                SettingUp: SetupLog.IsBeingWritten(SetupLog.PathIn(AppPaths.DataDir))),
            Exit);
        recording.StateChanged += (_, _) => Updater.InstallIfQuiet();
        recording.Processor.Changed += () => _dispatcher.TryEnqueue(Updater.InstallIfQuiet);
        Updater.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppUpdater.Available)) _dispatcher.TryEnqueue(_tray.Refresh);
        };
        AnnounceUpdate();
        Updater.Start();
        recording.Processor.HeldForEngineUpdate += dir => _dispatcher.TryEnqueue(() =>
            _tray.Notify(Loc.L("Расшифрую после обновления движка"), Path.GetFileName(Path.TrimEndingDirectorySeparator(dir))));
        ApplyCapsuleTheme();
        ApplyFloatingPanel();
        _tray.Refresh();
    }

    /// <summary>
    /// At launch, before the recorder and the MCP server: the engine code that came with this app goes into the data
    /// folder when its version differs, as the Mac's Engine.syncCode. A file held open fails it for this launch only.
    /// </summary>
    public static void SyncEngineCode()
    {
        if (Setup.SetupContext.FindEngineFolder() is not { } source
            || string.Equals(Path.GetFullPath(source).TrimEnd('\\'), Path.GetFullPath(AppPaths.DataDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            if (!EngineSync.Sync(source, AppPaths.DataDir, EngineSync.Version(source)))
            {
                Log(new IOException("The engine code was not fully copied into the data folder; the next launch tries again."));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log(error);
        }
    }

    /// <summary>
    /// After an app update the venv may not match uv.lock: the queue is held now, before the calls of the last run come
    /// back, and the update runs in the background. False: the engine is up to date.
    /// </summary>
    public bool BeginEngineUpdate() => _updater?.Begin() == true;

    public void RunEngineUpdate()
    {
        if (_updater is { } updater)
        {
            _ = updater.RunAsync();
        }
    }

    /// <summary>App updates (About and the tray); null before <see cref="Attach"/> and in the demo.</summary>
    public AppUpdater? Updater { get; private set; }

    /// <summary>After a relaunch into a newer version: one notification, as on the Mac. A build without updates says nothing.</summary>
    private void AnnounceUpdate()
    {
        if (Updater is not { IsSupported: true } updater || updater.CurrentVersion.Length == 0) return;
        var current = updater.CurrentVersion;
        if (Sozvon.Core.Updates.AppUpdates.UpdatedFrom(current, _store.Settings.LastRunVersion) is not null)
        {
            _tray.Notify(Loc.L("Sozvon обновлён до %@", current), Loc.L("Что нового"));
        }
        _store.Settings.LastRunVersion = current;
    }

    /// <summary>The capsule alone, for the demo states: it follows the theme but drives nothing.</summary>
    public void AttachDemo(CapsuleWindow capsule)
    {
        _capsule = capsule;
        capsule.Rendered += (_, _) => ApplyFloatingPanel();
        ApplyCapsuleTheme();
    }

    public void SetFloatingPanel(bool visible) => _store.Settings.FloatingPanel = visible;

    /// <summary>The engine for the model calls are transcribed with; only Ready counts as a finished install (SetupFlow).</summary>
    public EngineStateKind EngineState() => Sozvon.Core.Engine.EngineState.Evaluate(_layout, _engineSettings.Model);

    /// <summary>
    /// The wizard runs as its own process, so the tray and the capsule stay as they are meanwhile. Without a step it
    /// continues where it was closed (SetupFlow.OpenAt); "Finish Setup…" in Settings opens the model choice.
    /// </summary>
    /// <param name="model">The model the wizard preselects (its key); null: the one in .env.</param>
    public void OpenSetup(int? step = null, string? model = null)
    {
        // One setup.ps1 at a time, as the Mac's single EngineInstaller: the wizard waits for the background update.
        if (_updater?.IsRunning == true)
        {
            _tray.Notify(Loc.L("Обновляю движок…"));
            return;
        }
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add("--setup");
            if (step is { } at)
            {
                start.ArgumentList.Add("--step");
                start.ArgumentList.Add(at.ToString(CultureInfo.InvariantCulture));
            }
            if (model is not null)
            {
                start.ArgumentList.Add("--model");
                start.ArgumentList.Add(model);
            }
            var setup = System.Diagnostics.Process.Start(start);
            if (setup is not null)
            {
                // A finished install brings the shared MCP server up; an engine update brings the new server.py.
                setup.EnableRaisingEvents = true;
                // The wizard may have chosen another calls folder: the app follows it, which restarts the server too.
                setup.Exited += (_, _) => _dispatcher.TryEnqueue(() =>
                {
                    // Finished, or closed halfway: the tray says which.
                    _tray.Refresh();
                    var chosen = Sozvon.Core.Calls.CallsFolder.Current(AppPaths.SettingsFile, AppPaths.DefaultCallsDir,
                        Environment.GetEnvironmentVariable("SOZVON_CALLS_DIR"));
                    if (Sozvon.Core.Calls.CallsFolder.SamePath(chosen, AppPaths.CallsDir))
                    {
                        _ = _mcp.RestartAsync();
                    }
                    else
                    {
                        AppPaths.ChangeCallsDir(chosen);
                    }
                });
            }
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Log(error);
        }
    }

    /// <param name="page">Null ("Open", a click on the tray icon): the page the window was closed on, Calls the first time.</param>
    public void OpenWindow(AppPage? page)
    {
        try
        {
            _window ??= CreateWindow();
            _window.Show(page);
            _ = _calls!.RefreshAsync();
        }
        catch (Exception error)
        {
            // Dispatcher callbacks do not reach Application.UnhandledException; the tray must survive a window failure.
            Log(error);
        }
    }

    public void OpenCall(string id)
    {
        OpenWindow(AppPage.Calls);
        _calls!.SelectCall(id);
    }

    /// <summary>Sozvon launched again. While this one is quitting the launch is kept, and it starts again once the quit is done.</summary>
    private void OnActivated()
    {
        if (_exiting)
        {
            _launchedWhileExiting = true;
            return;
        }
        OpenWindow(AppPage.Calls);
    }

    public async void Exit()
    {
        if (_exiting)
        {
            return;
        }
        _exiting = true;
        try
        {
            if (_recording is { } recording)
            {
                await recording.ShutdownAsync();
            }
        }
        catch (Exception error)
        {
            Log(error);
        }
        _mcp.Stop();
        _tray.Dispose();
        _window?.CloseForExit();
        if (_launchedWhileExiting)
        {
            // The new launch handed itself to this process and ended: without a restart no Sozvon would be left.
            try
            {
                RestartNow();
                return;
            }
            catch (Exception error)
            {
                Log(error);
            }
        }
        Application.Current.Exit();
    }

    private void RestartNow()
    {
        _tray.Dispose();
        var failure = AppInstance.Restart("");
        Marshal.ThrowExceptionForHR((int)failure);
    }

    /// <summary>The other instance is gone once its key is free; this process registers it and goes on as the only Sozvon.</summary>
    private static AppInstance WaitForKey(string key)
    {
        var deadline = DateTime.UtcNow + TakeoverTimeout;
        while (true)
        {
            Thread.Sleep(500);
            var instance = AppInstance.FindOrRegisterForKey(key);
            if (instance.IsCurrent)
            {
                return instance;
            }
            if (DateTime.UtcNow >= deadline)
            {
                // Still held: that Sozvon is stuck rather than quitting, and a second one must not run beside it.
                Log(new TimeoutException($"another Sozvon holds {key} and does not answer"));
                Environment.Exit(1);
            }
        }
    }

    /// <summary>
    /// An error nobody caught, in a window or a control: logged and said, but it does not take the tray, the capsule
    /// and a recording in progress down with it. A timer failing on every tick is said once a minute, not on each tick.
    /// </summary>
    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        e.Handled = true;
        if (_current is { } host && DateTime.UtcNow - host._errorSaid > TimeSpan.FromMinutes(1))
        {
            host._errorSaid = DateTime.UtcNow;
            host._tray.Notify(Loc.L("Не получилось: подробности в журнале программы."));
        }
    }

    internal static void Log(Exception error)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.AppendAllText(Path.Combine(AppPaths.DataDir, "app-errors.log"), $"{DateTime.Now:O} {error}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // Nothing more can be done about a failing log.
        }
    }

    private MainWindow CreateWindow()
    {
        var voices = new VoiceStore(_layout, _engineSettings.Options);
        var actions = new CallActions(AppPaths.DataDir, _engineSettings, () => _recording, voices);
        // Edits, notes and deletions reach the own server too; a run asked for while one goes is folded into one more.
        actions.Changed += selected => _ = _server.SyncAsync();
        _calls = new CallsViewModel(_repository, _store.Settings, _engineSettings, actions);
        var integrations = new IntegrationsViewModel(_mcp, AssistantHome.FromEnvironment(), _mcp.Endpoint);
        // The demo runs no recorder: its Settings get a shortcut nobody has registered or taken.
        var settings = new SettingsViewModel(_store, _engineSettings, _layout, _startupLanguage, Relaunch, integrations, SignIn,
            new ServerViewModel(_server, AppPaths.EnvFile), _recording?.MarkShortcut ?? new Sozvon.Core.Calls.MarkShortcut(), _checks)
        {
            CallsFolder = CallsFolder,
        };
        var profiles = Path.Combine(AppPaths.DataDir, "profiles");
        var myVoice = new MyVoice(voices, AppPaths.DataDir, _engineSettings);
        var projects = new ProjectsPage(profiles, _repository, voices, () => _ = _calls.RefreshAsync());
        return new MainWindow(_calls, settings, projects, new VoicesPage(myVoice, profiles), myVoice);
    }

    /// <summary>
    /// Another calls folder, from Settings or the wizard: the list reads it, the MCP server starts again with its
    /// SOZVON_CALLS_DIR, and the next recordings and runs go there (they read <see cref="AppPaths.CallsDir"/> each time).
    /// </summary>
    private void OnCallsDirChanged()
    {
        _ = _mcp.RestartAsync();
        CallsFolder.Refresh();
        _ = _calls?.RefreshAsync();
    }

    private static ServerConfig SavedServer()
    {
        var values = SettingsValues.Load(AppPaths.EnvFile, detect: () => Assistant.None);
        return new ServerConfig(values.ServerUrl, values.ServerPassword);
    }

    /// <summary>The port from SOZVON_MCP_PORT (a test run keeps off the real one) and the password of this data folder.</summary>
    private static McpEndpoint McpEndpoint()
    {
        var port = Mcp.Port(Environment.GetEnvironmentVariable(Mcp.PortVariable));
        try
        {
            return new McpEndpoint(port, Mcp.Token(AppPaths.DataDir));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unwritable data folder: a password for this run only; the assistants connect again after the fix.
            Log(error);
            return new McpEndpoint(port, Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        }
    }

    private void OnSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Theme))
        {
            _window?.ApplyTheme(_store.Settings.Theme);
            ApplyCapsuleTheme();
        }
        else if (e.PropertyName == nameof(AppSettings.AudioRetention))
        {
            OnRetentionChanged();
        }
        else if (e.PropertyName == nameof(AppSettings.PlaySounds) && _store.Settings.PlaySounds)
        {
            _ = Chimes.PlayAsync(Chime.Start); // as on the Mac: turning the sounds on lets them be heard
        }
        else if (e.PropertyName is nameof(AppSettings.FloatingPanel) or nameof(AppSettings.CapsuleWhenIdle))
        {
            ApplyFloatingPanel();
            _tray.Refresh();
        }
        else if (e.PropertyName == nameof(AppSettings.QuietRecordingIcon))
        {
            _tray.Refresh();
        }
    }

    /// <summary>A shorter "Delete audio automatically" that removes audio right now asks first, as on the Mac.</summary>
    private async void OnRetentionChanged()
    {
        var choice = _store.Settings.AudioRetention;
        if (choice == _retention || _cleanup is null)
        {
            return;
        }
        try
        {
            var (calls, bytes) = _cleanup.Preview(choice);
            if (calls > 0 && _window is not null)
            {
                var sure = await _window.ConfirmAsync(
                    Loc.L("Удалить аудио %@ звонков?", calls),
                    Loc.L("У звонков старше %@ дн. удалится звук (%@). Расшифровки, итоги и заметки останутся, но плеер и «Расшифровать заново» для них пропадут. Вернуть звук будет нельзя.",
                          Sozvon.Core.Calls.AudioRetention.Days(choice), CallFormat.Size(bytes)),
                    Loc.L("Удалить аудио"));
                if (!sure)
                {
                    _store.Settings.AudioRetention = _retention;
                    return;
                }
            }
            _retention = choice;
            _cleanup.Run();
        }
        catch (Exception error)
        {
            Log(error);
        }
    }

    private void ApplyCapsuleTheme() => _capsule?.ApplyTheme(_store.Settings.Theme switch
    {
        AppTheme.Light => ElementTheme.Light,
        AppTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    });

    /// <summary>The capsule on screen or not, by the Mac's rule, after every state it draws and every change of the settings.</summary>
    private void ApplyFloatingPanel()
    {
        if (_capsule is not { } capsule)
        {
            return;
        }
        var model = capsule.Model;
        var counting = model is { Phase: CapsulePhase.Prompt, AutoStartSeconds: not null } or { Phase: CapsulePhase.Recording, Hint: CapsuleHint.StopCountdown };
        capsule.SetOnScreen(Sozvon.Core.Settings.PanelVisibility.Shows(
            active: model.Phase != CapsulePhase.Idle, counting, _store.Settings.FloatingPanel, _store.Settings.CapsuleWhenIdle));
    }

    private static bool ResolvesToRussian(AppLanguage language) => language switch
    {
        AppLanguage.Russian => true,
        AppLanguage.English => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru",
    };
}
