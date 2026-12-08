using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Sozvon.App.Settings;
using Sozvon.App.Strings;
using Sozvon.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace Sozvon.App.Shell;

/// <summary>
/// App updates through Velopack, as the Mac's AppUpdater through Sparkle. Feed: releases.win.json of the latest GitHub
/// release. «Обновлять автоматически» (on by default): once a day it looks, downloads in the background and installs in a
/// quiet moment (<see cref="AppUpdates.CanInstallQuietly"/>), Sozvon restarts in a few seconds. Off: once a day it only
/// looks, About and the tray say «Доступна версия …», the user installs. A build that Velopack did not install (from the
/// repository, install-local.ps1) has no updates: «В этой сборке обновления выключены».
/// </summary>
public sealed partial class AppUpdater : ObservableObject
{
    /// <summary>A folder or an address with releases.win.json instead of GitHub, for a test install.</summary>
    public const string FeedVariable = "SOZVON_UPDATE_FEED";

    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private readonly AppSettings _settings;
    private readonly Func<UpdateActivity> _activity;
    private readonly Action _quitForUpdate;
    private readonly UpdateManager? _manager;
    private readonly DispatcherQueue _dispatcher;
    private DispatcherQueueTimer? _timer;
    private UpdateInfo? _found;
    private bool _downloaded;
    private bool _busy;

    public AppUpdater(AppSettings settings, Func<UpdateActivity> activity, Action quitForUpdate)
    {
        _settings = settings;
        _activity = activity;
        _quitForUpdate = quitForUpdate;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        try
        {
            var options = new UpdateOptions { ExplicitChannel = AppUpdates.Channel };
            // A test install reads its feed from a folder or an address of its own, never the real releases.
            var manager = Environment.GetEnvironmentVariable(FeedVariable) is { Length: > 0 } feed
                ? new UpdateManager(feed, options)
                : new UpdateManager(new GithubSource(AppUpdates.Repository, null, false), options);
            _manager = manager.IsInstalled ? manager : null;
        }
        catch (Exception error)
        {
            AppHost.Log(error);
        }
    }

    /// <summary>Installed by Velopack: there is somewhere to update.</summary>
    public bool IsSupported => _manager is not null;

    /// <summary>A newer version that is not installed yet, or null.</summary>
    [ObservableProperty] public partial string? Available { get; private set; }

    /// <summary>«Проверено 8 декабря, 12:00», «Проверяю…», or why the last check failed.</summary>
    [ObservableProperty] public partial string Status { get; private set; } = "";

    public string CurrentVersion => _manager?.CurrentVersion?.ToString() ?? "";

    /// <summary>Starts the minute timer: the daily check, and a downloaded update waiting for a quiet moment.</summary>
    public void Start()
    {
        if (_manager is null)
        {
            Status = Loc.L("В этой сборке обновления выключены");
            return;
        }
        ShowLastCheck();
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = Tick;
        _timer.Tick += (_, _) => _ = PollAsync();
        _timer.Start();
        _ = PollAsync();
    }

    /// <summary>On every state change too (a recording ended, a window closed): a waiting update may go in now.</summary>
    public void InstallIfQuiet()
    {
        if (_manager is null || !_downloaded || _found is null || !AppUpdates.CanInstallQuietly(_activity())) return;
        Install();
    }

    /// <summary>«Проверить обновления»: an update already downloaded installs at once; otherwise look now and, found, download and install.</summary>
    public async Task CheckNowAsync()
    {
        if (_manager is null || _busy) return;
        if (!AppUpdates.CanCheckNow(_activity()))
        {
            Status = Loc.L("Идёт запись или расшифровка: проверь обновления, когда она закончится");
            return;
        }
        if (_downloaded && _found is not null)
        {
            Install();
            return;
        }
        if (await CheckAsync() && await DownloadAsync() && AppUpdates.CanCheckNow(_activity()))
        {
            Install();
        }
    }

    private async Task PollAsync()
    {
        if (_manager is null || _busy) return;
        if (AppUpdates.IsDue(_settings.LastUpdateCheck, DateTimeOffset.Now) && await CheckAsync() && _settings.AutoUpdate)
        {
            await DownloadAsync();
        }
        InstallIfQuietAutomatically();
    }

    /// <summary>Automatic mode installs by itself; manual mode waits for the user's «Проверить обновления».</summary>
    private void InstallIfQuietAutomatically()
    {
        if (_settings.AutoUpdate) InstallIfQuiet();
    }

    private async Task<bool> CheckAsync()
    {
        _busy = true;
        Status = Loc.L("Проверяю…");
        try
        {
            var found = await _manager!.CheckForUpdatesAsync();
            _settings.LastUpdateCheck = DateTimeOffset.Now;
            _found = found;
            Available = found?.TargetFullRelease.Version.ToString();
            ShowLastCheck();
            return found is not null;
        }
        catch (Exception error)
        {
            AppHost.Log(error);
            Status = Loc.L("Не получилось проверить обновления: %@", error.Message);
            return false;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<bool> DownloadAsync()
    {
        if (_found is null) return false;
        _busy = true;
        try
        {
            await _manager!.DownloadUpdatesAsync(_found);
            _downloaded = true;
            return true;
        }
        catch (Exception error)
        {
            AppHost.Log(error);
            Status = Loc.L("Не получилось скачать обновление: %@", error.Message);
            return false;
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Velopack's updater waits for this process to end, puts the new version in place and starts it again.</summary>
    private void Install()
    {
        try
        {
            _timer?.Stop();
            _manager!.WaitExitThenApplyUpdates(_found!.TargetFullRelease, silent: true, restart: true);
            _quitForUpdate();
        }
        catch (Exception error)
        {
            AppHost.Log(error);
            Status = Loc.L("Не получилось установить обновление: %@", error.Message);
            _timer?.Start();
        }
    }

    private void ShowLastCheck() =>
        Status = _settings.LastUpdateCheck is { } at ? Loc.L("Проверено %@", at.ToLocalTime().ToString("g", Loc.Culture)) : "";
}
