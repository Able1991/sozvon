using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sozvon.App.Shell;
using Sozvon.App.Strings;
using Sozvon.Core.Assistants;
using Sozvon.Core.Automation;
using Sozvon.Core.Diagnostics;
using Sozvon.Core.Engine;
using Sozvon.Core.Calls;
using Sozvon.Core.Settings;

namespace Sozvon.App.Settings;

/// <summary>The Settings page: the persisted values, and what the app can really report about itself.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly EngineSettings _engine;
    private readonly EngineLayout _layout;
    private readonly AppLanguage _startupLanguage;
    private readonly MarkShortcut _markShortcut;
    private readonly Relauncher _relaunch;

    public SettingsViewModel(SettingsStore store, EngineSettings engine, EngineLayout layout, AppLanguage startupLanguage, Relauncher relaunch,
        IntegrationsViewModel integrations, SignInSetting signIn, ServerViewModel server, MarkShortcut markShortcut, AssistantChecks checks)
    {
        Server = server;
        Integrations = integrations;
        Checks = checks;
        checks.Changed += (_, _) => ShowChecks();
        SignIn = signIn;
        _store = store;
        _engine = engine;
        _layout = layout;
        _startupLanguage = startupLanguage;
        _markShortcut = markShortcut;
        _relaunch = relaunch;
        RelaunchCommand = new RelayCommand(relaunch.Request, () => !relaunch.Waiting);
        _store.PropertyChanged += OnStoreChanged;
        Settings.PropertyChanged += OnSettingsChanged;
        markShortcut.Changed += () => OnPropertyChanged(nameof(MarkShortcutTaken));
        relaunch.WaitingChanged += (_, _) =>
        {
            RelaunchCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(RelaunchButtonText));
        };
    }

    public AppSettings Settings => _store.Settings;

    public IRelayCommand RelaunchCommand { get; }

    /// <summary>Claude Code, Codex and Cursor connected to the shared MCP server.</summary>
    public IntegrationsViewModel Integrations { get; }

    /// <summary>Open at sign-in, read from Windows each time.</summary>
    public SignInSetting SignIn { get; }

    /// <summary>The own server and its sync (the Cloud tab).</summary>
    public ServerViewModel Server { get; }

    public int ThemeIndex
    {
        get => (int)Settings.Theme switch { 1 => 0, 2 => 1, _ => 2 };
        set => Settings.Theme = value switch { 0 => AppTheme.Light, 1 => AppTheme.Dark, _ => AppTheme.System };
    }

    public int LanguageIndex
    {
        get => (int)Settings.Language;
        set => Settings.Language = (AppLanguage)value;
    }

    public string DisplayName
    {
        get => _engine.Name;
        set
        {
            if (value != _engine.Name)
            {
                Settings.DisplayName = value;
            }
        }
    }

    public int SpeechModelIndex
    {
        get => (int)_engine.Model;
        set
        {
            if (value >= 0 && value != (int)_engine.Model)
            {
                Settings.SpeechModelChoice = (WhisperModel)value;
            }
        }
    }

    /// <summary>"Для русского": the same model, GigaAM or Parakeet, in the order of <see cref="RussianModels"/>.</summary>
    public static IReadOnlyList<WhisperModel?> RussianModels { get; } = [null, WhisperModel.GigaAm, WhisperModel.GigaAmMulti, WhisperModel.Parakeet];

    public int RussianModelIndex
    {
        get => Math.Max(0, RussianModels.ToList().IndexOf(_engine.ModelRu));
        set
        {
            if (value < 0 || value >= RussianModels.Count || RussianModels[value] == _engine.ModelRu) return;
            try
            {
                _engine.ModelRu = RussianModels[value];
                RussianModelError = "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                RussianModelError = e.Message;
            }
            OnPropertyChanged();
            ShowModels();
        }
    }

    /// <summary>Why .env could not take the model for Russian; empty when it did.</summary>
    public string RussianModelError { get; private set; } = "";

    public bool HasRussianModelError => RussianModelError.Length > 0;

    /// <summary>Only after a Whisper model: its language detection sorts the tracks.</summary>
    public bool OffersRussianModel => _engine.Model.IsWhisper();

    /// <summary>The engine block's line for the second model: shown while Russian tracks go to one.</summary>
    public bool HasRussianModel => _engine.RussianModel is not null;

    public string RussianModelTitle => _engine.RussianModel?.Title() ?? "";

    public bool RussianModelMissing => _engine.RussianModel is { } ru && !ru.IsDownloaded(_layout.Data);

    public string RussianModelStatus => Loc.L(RussianModelMissing ? "Не скачана" : "Скачана");

    /// <summary>GigaAM knows only Russian: no languages to pick and no detection.</summary>
    public bool OnlyRussian => _engine.Model == WhisperModel.GigaAm;

    public bool ChoosesLanguages => !OnlyRussian;

    /// <summary>Only Whisper can change the language mid-speech.</summary>
    public bool OffersLanguageSwitching => _engine.Model.IsWhisper();

    /// <summary>Also when the Recognition tab is shown: a download in the setup may have finished meanwhile.</summary>
    public void ShowModels()
    {
        foreach (var name in new[] { nameof(RussianModelIndex), nameof(RussianModelError), nameof(HasRussianModelError), nameof(OffersRussianModel), nameof(HasRussianModel),
                                     nameof(RussianModelTitle), nameof(RussianModelMissing), nameof(RussianModelStatus), nameof(OnlyRussian),
                                     nameof(ChoosesLanguages), nameof(OffersLanguageSwitching) })
        {
            OnPropertyChanged(name);
        }
    }

    public bool LanguageSwitching
    {
        get => _engine.LanguageSwitch;
        set
        {
            if (value != _engine.LanguageSwitch)
            {
                Settings.LanguageSwitchingChoice = value;
            }
        }
    }

    /// <summary>The dropdown's index is the assistant (Claude, Codex, Cursor, none), as on the Mac.</summary>
    public int SummaryAssistantIndex
    {
        get => (int)_engine.Assistant;
        set
        {
            if (value >= 0 && value != (int)_engine.Assistant)
            {
                Settings.SummaryAssistantChoice = (Assistant)value;
                OnPropertyChanged(nameof(SummaryFooter));
                OnPropertyChanged(nameof(SummaryWarning));
                OnPropertyChanged(nameof(HasSummaryWarning));
                OnPropertyChanged(nameof(HasSummaryAssistant));
                ShowInstalled();
                // As on the Mac: a newly chosen assistant is asked at once whether it answers.
                Checks.Run(_engine.Assistant);
                ShowChecks();
            }
        }
    }

    /// <summary>"Язык саммари": 0 is the conversation's language, then Russian, English, Ukrainian, German, Spanish.</summary>
    public static IReadOnlyList<SpeechLanguage> SummaryLanguages { get; } = [SpeechLanguage.Auto, .. SpeechLanguages.Real];

    public int SummaryLanguageIndex
    {
        get => Math.Max(0, SummaryLanguages.ToList().IndexOf(_engine.SummaryLanguage));
        set
        {
            if (value < 0 || value >= SummaryLanguages.Count || SummaryLanguages[value] == _engine.SummaryLanguage) return;
            try
            {
                _engine.SummaryLanguage = SummaryLanguages[value];
                SummaryLanguageError = "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                SummaryLanguageError = e.Message;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(SummaryLanguageError));
            OnPropertyChanged(nameof(HasSummaryLanguageError));
        }
    }

    /// <summary>Why .env could not take the language; empty when it did.</summary>
    public string SummaryLanguageError { get; private set; } = "";

    public bool HasSummaryLanguageError => SummaryLanguageError.Length > 0;

    /// <summary>Whether each assistant's CLI answers through the summary's own command.</summary>
    public AssistantChecks Checks { get; }

    public bool HasSummaryAssistant => _engine.Assistant != Assistant.None;

    public bool SummaryCheckRunning => Checks.IsRunning(_engine.Assistant);

    public bool SummaryAnswers => Checks.Result(_engine.Assistant)?.State == AssistantCheckState.Ok;

    public bool SummaryNotAnswering => Checks.Result(_engine.Assistant)?.State == AssistantCheckState.Failed;

    public bool CanCheckSummary => !SummaryCheckRunning;

    /// <summary>The assistants whose program is not on this computer; read again by "Check again".</summary>
    public IReadOnlyList<Assistant> MissingAssistants { get; private set; } = AssistantInstall.Missing(AssistantHome.FromEnvironment());

    /// <summary>The chosen assistant's program is missing: no check to run, the install command instead.</summary>
    public bool SummaryAssistantMissing => HasSummaryAssistant && MissingAssistants.Contains(_engine.Assistant);

    public bool SummaryCheckVisible => HasSummaryAssistant && !SummaryAssistantMissing;

    /// <summary>Instead of "doesn't answer": a missing program is not a failed check, the command is right below.</summary>
    public string SummaryNotInstalled => SummaryAssistantMissing ? Loc.L(AssistantInstall.NotInstalledText, AssistantCli.Title(_engine.Assistant)) : "";

    /// <summary>"Check again" under the install commands: the programs looked for again, the chosen one asked again.</summary>
    public void RecheckAssistants()
    {
        MissingAssistants = AssistantInstall.Missing(AssistantHome.FromEnvironment());
        ShowInstalled();
        Checks.Run(_engine.Assistant);
        ShowChecks();
    }

    private void ShowInstalled()
    {
        foreach (var name in new[] { nameof(MissingAssistants), nameof(SummaryAssistantMissing), nameof(SummaryCheckVisible), nameof(SummaryNotInstalled) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>What the summary assistant's CLI said, with the hint how to fix it; empty when it answered or was not checked.</summary>
    public string SummaryCheckProblem => SummaryCheckVisible ? Checks.Problem(_engine.Assistant) ?? "" : "";

    public bool HasSummaryCheckProblem => SummaryCheckProblem.Length > 0;

    /// <summary>"Check": the same one-word request again.</summary>
    public void CheckSummary() => Checks.Run(_engine.Assistant);

    /// <summary>The Assistants tab opened: the summary assistant and every connected one, once per launch.</summary>
    public async Task AssistantsAppearedAsync()
    {
        Checks.RunOnce(_engine.Assistant);
        if (!Integrations.Busy)
        {
            await Integrations.RefreshAsync();
        }
        foreach (var row in Integrations.Rows.Where(r => r.IsConnected))
        {
            Checks.RunOnce(row.Assistant);
        }
        ShowChecks();
    }

    /// <summary>"Connect" pressed: then the assistant is asked whether it answers, as on the Mac.</summary>
    public async Task ActAsync(AssistantRow row)
    {
        var connecting = row.Connection != McpConnection.Connected;
        await Integrations.ActAsync(row);
        if (connecting)
        {
            Checks.Run(row.Assistant);
        }
        ShowChecks();
    }

    /// <summary>The connected assistants whose check failed, one line each.</summary>
    public string ConnectionProblems =>
        string.Join("\n", Integrations.Rows.Where(r => r.IsConnected).Select(r => Checks.Problem(r.Assistant)).OfType<string>());

    public bool HasConnectionProblems => ConnectionProblems.Length > 0;

    private void ShowChecks()
    {
        foreach (var row in Integrations.Rows)
        {
            row.NotAnswering = row.IsConnected && Checks.Result(row.Assistant)?.State == AssistantCheckState.Failed;
            row.CheckProblem = Checks.Problem(row.Assistant) ?? "";
        }
        foreach (var name in new[] { nameof(SummaryCheckRunning), nameof(SummaryAnswers), nameof(SummaryNotAnswering), nameof(CanCheckSummary),
                                     nameof(SummaryCheckProblem), nameof(HasSummaryCheckProblem), nameof(ConnectionProblems), nameof(HasConnectionProblems) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// Where the text goes, under the dropdown: the Mac's words without project discovery, which is off on Windows,
    /// and "this computer" for "this Mac".
    /// </summary>
    public string SummaryFooter => _engine.Assistant switch
    {
        Assistant.Claude => Loc.L("Саммари. Текст уходит в Anthropic."),
        Assistant.Codex => Loc.L("Саммари. Текст уходит в OpenAI."),
        Assistant.Cursor => Loc.L("Саммари. Текст уходит в Cursor и к выбранной там модели."),
        Assistant.OpenCode => Loc.L("Саммари. Текст уходит к провайдеру, выбранному в OpenCode."),
        _ => Loc.L("Без саммари. Ничего не покидает компьютер."),
    };

    /// <summary>
    /// Codex, Cursor and OpenCode run on Windows only when chosen here (the engine picks only Claude by itself) and were not tried
    /// with the real programs; Cursor may also have no file sandbox there (docs/windows-port-checklist.md).
    /// </summary>
    public string SummaryWarning => _engine.Assistant switch
    {
        Assistant.Codex or Assistant.OpenCode => Loc.L("%@ на Windows ещё не проверен с настоящей программой: песочница, которую обещает производитель, может работать не так, как на Mac. Текст звонка уходит этому ассистенту.", Sozvon.Core.Assistants.AssistantCli.Title(_engine.Assistant)),
        Assistant.Cursor => Loc.L("%@ на Windows ещё не проверен с настоящей программой: песочница, которую обещает производитель, может работать не так, как на Mac. Текст звонка уходит этому ассистенту.", "Cursor")
            + "\n" + Loc.L("У Cursor на Windows может не быть файловой песочницы: тогда он сможет читать файлы и за пределами папки звонка."),
        _ => "",
    };

    public bool HasSummaryWarning => SummaryWarning.Length > 0;

    public IReadOnlyList<SpeechLanguage> CallLanguages
    {
        get => _engine.Languages;
        set => Settings.CallLanguagesChoice = SpeechLanguages.Serialize(value);
    }

    public string CallStartDescription => RecordsByItself
        ? Loc.L("Через %@ секунд, на панели можно отменить или начать сразу", CallAutomation.StartCountdown)
        : "Zoom, Google Meet, Telegram";

    public string StopAfterCallDescription => Loc.L("Через %@ секунд после конца звонка, на панели можно продолжить", CallAutomation.StopGrace);

    public string RecordingFooter => RecordsByItself
        ? Loc.L("Запись начинается сама, когда приложение для звонков включает микрофон. Согласие собеседников на запись на тебе.")
        : Loc.L("Запись начинается только по кнопке «Записать». Согласие собеседников на запись на тебе.");

    public bool NeedsRelaunch => Settings.Language != _startupLanguage;

    /// <summary>The button says what pressing it did: pressed during work, the restart comes when the work ends.</summary>
    public string RelaunchButtonText => _relaunch.Waiting
        ? Loc.L("Перезапустится, когда закончатся запись и расшифровка")
        : Loc.L("Перезапустить Sozvon");

    /// <summary>Another program holds Ctrl+Alt+I: the press marks nothing, and this says why rather than let it fail quietly.</summary>
    public bool MarkShortcutTaken => _markShortcut.Taken;

    public string MarkShortcutWarning =>
        Loc.L("Сочетание %@ занято другой программой. Отметить важное можно кнопкой на панели или в меню значка в трее.", MarkShortcut.Keys);

    public string SaveError => _store.SaveError;

    public bool HasSaveError => _store.SaveError.Length > 0;

    /// <summary>The same answer the tray and the recorder give: the venv and the marker of a finished install.</summary>
    public bool EngineInstalled => _layout.IsInstalled;

    /// <summary>The calls folder row: where the calls are, and "Change Folder…" with the move of the calls.</summary>
    public required CallsFolderChanger CallsFolder { get; init; }

    public string PhoneFolderText => Settings.PhoneFolder.Length > 0 ? Settings.PhoneFolder : Loc.L("Не выбрана");

    public bool HasPhoneFolder => Settings.PhoneFolder.Length > 0;

    /// <summary>The docs on recording in one tap with the iPhone shortcut, in the interface language.</summary>
    public Uri PhoneShortcutDocs => new($"https://able1991.github.io/sozvon/docs.html#{(Loc.IsRussian ? "" : "en-")}phone-shortcut");

    public string DataFolder => _layout.Data;

    /// <summary>
    /// "0.1.4 · сборка Windows, предварительная · de35056": the Mac's version (the latest tag, as build.sh takes it) and the
    /// commit, both written at build time. Windows has no releases yet, so this never reads like one.
    /// </summary>
    public string Version
    {
        get
        {
            var metadata = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value ?? "");
            var parts = new[] { metadata.GetValueOrDefault("SozvonVersion", ""), Loc.L("сборка Windows, предварительная"), metadata.GetValueOrDefault("SozvonCommit", "") };
            return string.Join(" · ", parts.Where(p => p.Length > 0));
        }
    }

    /// <summary>"Show Logs": the folder the scrubbed logs are written to, as the Mac's ~/Library/Logs/Sozvon/Diagnostics.</summary>
    public string DiagnosticsFolder => Path.Combine(_layout.Data, "Diagnostics");

    [ObservableProperty]
    public partial bool CollectingLogs { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogsError))]
    public partial string LogsError { get; private set; } = "";

    public bool HasLogsError => LogsError.Length > 0;

    /// <summary>
    /// The checks and the scrubbed logs, as the Mac's diagnostics zip holds them, written to <see cref="DiagnosticsFolder"/>
    /// off the UI thread and shown in Explorer. SOZVON_DIAGNOSTICS_NO_OPEN=1 (a test run) leaves Explorer closed.
    /// </summary>
    public async Task ShowLogsAsync()
    {
        if (CollectingLogs) return;
        CollectingLogs = true;
        LogsError = "";
        var folder = DiagnosticsFolder;
        try
        {
            var checks = await DiagnosticChecksAsync();
            var homes = new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("USERPROFILE") ?? "" };
            var (data, calls) = (_layout.Data, Shell.AppPaths.CallsDir);
            await Task.Run(() => DiagnosticArchive.WriteFolder(checks, Path.Combine(data, "Logs"), data, calls, homes, folder));
            if (Environment.GetEnvironmentVariable("SOZVON_DIAGNOSTICS_NO_OPEN") != "1")
            {
                System.Diagnostics.Process.Start("explorer.exe", $"\"{folder}\"")?.Dispose();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            LogsError = Loc.L("Не получилось собрать журналы: %@", e.Message);
        }
        finally
        {
            CollectingLogs = false;
        }
    }

    /// <summary>What the Mac's checks.txt says that Windows can tell: the engine, the model, the disk, the MCP server, the versions.</summary>
    private async Task<IReadOnlyList<DiagnosticCheck>> DiagnosticChecksAsync()
    {
        var model = _engine.Model;
        var free = DiagnosticChecks.FreeBytes(_layout.Data);
        var disk = DiagnosticChecks.DiskState(free);
        var health = await McpHealth.ProbeAsync(Integrations.Endpoint);
        return
        [
            new("python", Loc.L("Окружение Python"), _layout.IsInstalled ? DiagnosticState.Ok : DiagnosticState.Problem,
                Loc.L(_layout.IsInstalled ? "Установлен" : "Не установлен")),
            new("model", Loc.L("Модель распознавания"), model.IsDownloaded(_layout.Data) ? DiagnosticState.Ok : DiagnosticState.Problem,
                Loc.L(model.IsDownloaded(_layout.Data) ? "%@ скачана" : "%@ не скачана", model.Key())),
            new("disk", Loc.L("Свободное место"), disk, free is not { } bytes ? Loc.L("Не удалось узнать") : disk switch
            {
                DiagnosticState.Problem => Loc.L("Почти нет места: %@", Calls.CallFormat.Size(bytes)),
                DiagnosticState.Warning => Loc.L("Мало места: %@", Calls.CallFormat.Size(bytes)),
                _ => Loc.L("Свободно %@", Calls.CallFormat.Size(bytes)),
            }),
            new("mcp", Loc.L("MCP-сервер"), health.State == McpHealthState.Listening ? DiagnosticState.Ok : DiagnosticState.Problem, health.State switch
            {
                McpHealthState.Listening => Loc.L("Отвечает на порту %@", Integrations.Endpoint.Port),
                McpHealthState.Unauthorized => Loc.L("На порту другой сервер или другой пароль"),
                McpHealthState.Unexpected => Loc.L("Неожиданный ответ, код %@", health.StatusCode ?? 0),
                McpHealthState.Error => health.Message,
                _ => Loc.L("Не отвечает. Подробности в mcp.log."),
            }),
            new("versions", Loc.L("Версии"), DiagnosticState.Ok, Version),
        ];
    }

    private bool RecordsByItself => CallAutomation.Mode(Settings.CallStartAction) == CallStartMode.Record;

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SaveError));
        OnPropertyChanged(nameof(HasSaveError));
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Theme))
        {
            OnPropertyChanged(nameof(ThemeIndex));
        }
        else if (e.PropertyName == nameof(AppSettings.Language))
        {
            OnPropertyChanged(nameof(LanguageIndex));
            OnPropertyChanged(nameof(NeedsRelaunch));
        }
        else if (e.PropertyName == nameof(AppSettings.PhoneFolder))
        {
            OnPropertyChanged(nameof(PhoneFolderText));
            OnPropertyChanged(nameof(HasPhoneFolder));
        }
        else if (e.PropertyName == nameof(AppSettings.SpeechModelChoice))
        {
            ShowModels();
        }
        else if (e.PropertyName == nameof(AppSettings.CallStartAction))
        {
            OnPropertyChanged(nameof(CallStartDescription));
            OnPropertyChanged(nameof(RecordingFooter));
        }
    }
}
