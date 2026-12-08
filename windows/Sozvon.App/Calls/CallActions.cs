using System.IO;
using Sozvon.App.Recording;
using Sozvon.App.Settings;
using Sozvon.App.Strings;
using Sozvon.App.VoicePrints;
using Sozvon.Core.Calls;
using Sozvon.Core.Engine;
using Sozvon.Core.Foundation;
using Sozvon.Core.Server;
using Sozvon.Core.Settings;

namespace Sozvon.App.Calls;

/// <summary>
/// What the card does to a call: transcript edits, the queue, the Recycle Bin. Every change ends in
/// <see cref="Changed"/>, and the list and the card read the call again.
/// </summary>
public sealed class CallActions(string dataDir, EngineSettings engine, Func<RecordingController?> recording, VoiceStore voices)
{
    /// <summary>A call changed on disk; the id of the call to select afterwards, or null to keep the selection.</summary>
    public event Action<string?>? Changed;

    public bool CanTranscribe => recording() is not null;

    /// <summary>The engine's ffmpeg: the trim panel decodes the waveform with it.</summary>
    public string Ffmpeg => Path.Combine(dataDir, ".venv", "Scripts", "ffmpeg.exe");

    /// <summary>
    /// "≈ 12 мин" for a call waiting in the queue, from the speed of this computer; empty without it. The running call's
    /// time left is the tray's: the list is not redrawn while it runs, and a stale "left" would mislead.
    /// </summary>
    public string WaitEstimate(CallRecord call) =>
        recording()?.Processor.Estimate(call.Folder) is ({ } total, null) ? Sozvon.Core.Engine.EstimateText.Duration(total, Loc.L) : "";

    /// <summary>trim_call.py is cutting this call right now.</summary>
    public bool IsTrimming(CallRecord call) => !call.IsDemo && call.Folder.Length > 0 && recording()?.Processor.IsTrimming(call.Folder) == true;

    /// <summary>Remembers speakers' voices with the engine.</summary>
    public VoiceStore Voices { get; } = voices;

    /// <summary>The calls moved to the Recycle Bin in this run, for Ctrl+Z; the own server's lists follow them.</summary>
    public CallTrash TrashBin { get; } = new(dataDir, new ShellRecycler(), () => HasServer(dataDir));

    /// <summary>Whether there is a deleted call Ctrl+Z would bring back.</summary>
    public bool CanUndoTrash => TrashBin.CanUndo;

    /// <summary>Calls whose "Names right?" bar got "Not now", while the app runs.</summary>
    public HashSet<string> VoicesDismissed { get; } = [];

    /// <summary>Learns the voices from the call, then the list and the card read the voices again.</summary>
    public async Task RememberVoicesAsync(CallRecord call, IEnumerable<string> names)
    {
        if (!call.HasAudio || IsEditLocked(call))
        {
            return;
        }
        await Voices.EnrollAsync(names, call.ProjectSlug, call.Folder, engine.Name);
        Changed?.Invoke(null);
    }

    /// <summary>Being recorded, transcribed or waiting for it: not deleted, transcribed again or edited.</summary>
    public bool IsBusy(CallRecord call)
    {
        if (call.IsDemo || call.Folder.Length == 0)
        {
            return false;
        }
        return call.IsQueued || IsBusyFolder(call.Folder);
    }

    /// <summary>Being recorded into, transcribed or waiting in the queue.</summary>
    public bool IsBusyFolder(string folder)
    {
        var controller = recording();
        return controller?.Processor.Contains(folder) == true
            || (controller?.RecordingDirectory is { } dir && SameFolder(dir, folder));
    }

    /// <summary>Busy here, or call.json says processing (a run Sozvon didn't start): the engine would overwrite an edit.</summary>
    public bool IsEditLocked(CallRecord call) => call.IsDemo || IsBusy(call) || call.Status == CallStatus.Processing;

    /// <summary>The engine is transcribing this call right now.</summary>
    public bool IsTranscribing(CallRecord call) =>
        call.Status == CallStatus.Processing
        || (recording()?.Processor.Running is { Kind: ProcessingKind.Transcribe } job && SameFolder(job.Dir, call.Folder));

    /// <summary>The recording goes into this call's folder right now.</summary>
    public bool IsRecording(CallRecord call) =>
        !call.IsDemo && call.Folder.Length > 0 && recording()?.RecordingDirectory is { } dir && SameFolder(dir, call.Folder);

    /// <summary>Waiting in the engine's queue.</summary>
    public bool IsWaiting(CallRecord call) =>
        call.IsQueued || recording()?.Processor.Waiting.Any(j => SameFolder(j.Dir, call.Folder)) == true;

    /// <summary>The summary is being made again right now.</summary>
    public bool IsSummarizing(CallRecord call) =>
        recording()?.Processor.Running is { Kind: ProcessingKind.SummaryOnly } job && SameFolder(job.Dir, call.Folder);

    public string? RenameSpeaker(CallRecord call, string from, string to) => Edit(call, () => TranscriptEdit.RenameSpeaker(call.Folder, from, to),
        notFound: Loc.L("Говорящий «%@» не найден в расшифровке", from));

    public string? SwapSpeakers(CallRecord call, string a, string b) => Edit(call, () => TranscriptEdit.SwapSpeakers(call.Folder, a, b),
        notFound: Loc.L("Говорящий «%@» не найден в расшифровке", a));

    public string? ReassignLine(CallRecord call, TranscriptRow row, string to) => Edit(call, () => TranscriptEdit.ReassignLine(call.Folder, row.Line, row.Occurrence, to),
        notFound: Loc.L("Расшифровка изменилась, открой звонок заново"));

    public string? FixWord(CallRecord call, TranscriptRow row, string wrong, string right) => Edit(call, () => TranscriptEdit.FixWord(call.Folder, row.Line, row.Occurrence, wrong, right),
        notFound: Loc.L("Расшифровка изменилась, открой звонок заново"));

    /// <summary>The fix becomes an auto-replacement for the call's project, or for all calls without one.</summary>
    public string? Remember(string wrong, string right, Project? project)
    {
        try
        {
            ReplacementStore.Add(wrong, right, project?.Slug ?? "", dataDir);
            return null;
        }
        catch (Exception e) when (e is ReplacementException or IOException or UnauthorizedAccessException)
        {
            // In words, not the failure's code name ("NoProject").
            var reason = e switch
            {
                ReplacementException { Failure: ReplacementFailure.NoProject } => Loc.L("файл проекта не найден"),
                ReplacementException { Failure: ReplacementFailure.Corrupt } => Loc.L("файл повреждён"),
                ReplacementException => e.Message,
                _ => Loc.L("файл занят другой программой"),
            };
            return Loc.L("Не получилось запомнить замену: %@", reason);
        }
    }

    /// <summary>The call's project, when this computer has it.</summary>
    public Project? ProjectOf(CallRecord call) =>
        call.ProjectSlug.Length == 0 ? null : Project.All(Path.Combine(dataDir, "profiles")).FirstOrDefault(p => p.Slug == call.ProjectSlug);

    /// <summary>"Transcribe again…": the form with the call's answers, then the queue.</summary>
    public void Retranscribe(CallRecord call)
    {
        if (!IsBusy(call) && recording() is { } controller)
        {
            controller.Retranscribe(call.Folder);
        }
    }

    /// <summary>"Update summary": the engine writes a new summary from the transcript as it is now.</summary>
    public void Resummarize(CallRecord call)
    {
        if (!IsEditLocked(call) && recording() is { } controller && controller.Resummarize(call.Folder))
        {
            Changed?.Invoke(null);
        }
    }

    /// <summary>Why Trim is off for the call now, or null.</summary>
    public TrimUnavailable? TrimUnavailable(CallRecord call) =>
        call.TrimUnavailable(busy: IsBusy(call) || IsRecording(call) || call.Status == CallStatus.Processing || recording() is null);

    /// <summary>The cut, then the transcription again; the reason it did not, or null. The card let the files go first.</summary>
    public async Task<string?> TrimAsync(CallRecord call, double start, double end)
    {
        if (TrimUnavailable(call) is { } why)
        {
            return Loc.L(Sozvon.Core.Calls.Trim.Reason(why));
        }
        if (recording() is not { } controller)
        {
            return Loc.L(Sozvon.Core.Calls.Trim.Reason(Sozvon.Core.Calls.TrimUnavailable.Busy));
        }
        var problem = await controller.TrimAsync(call.Folder, start, end);
        Changed?.Invoke(null);
        return problem;
    }

    /// <summary>The silence hint goes away for this call for good.</summary>
    public void DismissTrimHint(CallRecord call)
    {
        if (!call.IsDemo && Sozvon.Core.Calls.Trim.DismissHint(call.Folder))
        {
            Changed?.Invoke(null);
        }
    }

    /// <summary>"×" on the "sounds like English" hint: never shown again for this call.</summary>
    public void DismissLanguageHint(CallRecord call)
    {
        if (!call.IsDemo && LanguageHint.Dismiss(call.Folder))
        {
            Changed?.Invoke(null);
        }
    }

    /// <summary>Settings already detect the heard language (or any): the hint offers no "Add to Settings".</summary>
    public bool LanguageInSettings(LanguageHint hint) => engine.Languages is var l && (l.Count == 0 || l.Contains(hint.Heard));

    /// <summary>"Add English" on the language hint: later calls detect it among the set languages.</summary>
    public void AddHeardLanguageToSettings(CallRecord call)
    {
        if (call.LanguageHint is { } hint && engine.AddLanguage(hint.Heard))
        {
            Changed?.Invoke(null);
        }
    }

    /// <summary>
    /// "Transcribe again" on the language hint: the call's languages plus the heard one, no form (the click was the
    /// question); a call waiting for its description gets the form.
    /// </summary>
    public bool TranscribeWithHeardLanguage(CallRecord call)
    {
        if (call.LanguageHint is not { } hint || IsBusy(call) || IsRecording(call) || recording() is not { } controller)
        {
            return false;
        }
        var languages = CallFile.Read(call.Folder).Text("languages") is { } raw ? SpeechLanguages.Parse(raw) : [];
        controller.Retranscribe(call.Folder, hint.Adding(languages));
        Changed?.Invoke(null);
        return true;
    }

    /// <summary>"Remove from queue": back to how it was before.</summary>
    public void RemoveFromQueue(CallRecord call)
    {
        if (recording()?.Processor.RemoveFromQueue(call.Folder) == true)
        {
            Changed?.Invoke(null);
        }
    }

    /// <summary>
    /// Dropped recordings become calls, one after another; the last one gets "What was the call about?", the others
    /// wait in the list for their description. The problems, one line per file that was not imported.
    /// </summary>
    public async Task<IReadOnlyList<string>> ImportAsync(IReadOnlyList<string> files, string callsDir, IProgress<(string Name, double Fraction)> progress)
    {
        var problems = new List<string>();
        string? last = null;
        var ffmpeg = Ffmpeg;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (!CallImport.IsSupported(file))
            {
                problems.Add(Loc.L("Не получилось импортировать «%@»", name) + ": " + Loc.L("этот формат не поддерживается"));
                continue;
            }
            progress.Report((name, 0));
            try
            {
                var dir = await Task.Run(() => CallImport.ImportAsync(file, callsDir, ffmpeg, new Progress<double>(f => progress.Report((name, f)))));
                CallFile.SetInfoPending(dir, true);
                last = dir;
                Changed?.Invoke(CallFile.CallId(dir));
            }
            catch (NoAudioException)
            {
                problems.Add(Loc.L("Не получилось импортировать «%@»", name) + ": " + Loc.L("В файле нет звуковой дорожки"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems.Add(Loc.L("Не получилось импортировать «%@»", name) + ": " + e.Message);
            }
        }
        if (last is not null)
        {
            recording()?.Retranscribe(last);
        }
        return problems;
    }

    /// <summary>
    /// Moves the call's folder to the Recycle Bin, as on the Mac without asking. The reason it didn't, or null. The
    /// shell does the moving on its own thread: it pumps messages while it works, which must not re-enter the UI.
    /// </summary>
    public async Task<string?> TrashAsync(CallRecord call, string? selectNext)
    {
        if (call.IsDemo || call.Folder.Length == 0)
        {
            return null;
        }
        if (IsBusy(call))
        {
            return Loc.L("Звонок сейчас записывается или расшифровывается");
        }
        Exception? serverProblem;
        try
        {
            // Own server: the next sync deletes the call there too. Only calls deleted here are ever deleted there.
            serverProblem = await Task.Run(() => TrashBin.Trash(call.Id, call.Folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Loc.L("Не получилось удалить звонок") + ": " + e.Message;
        }
        Changed?.Invoke(selectNext);
        return serverProblem is null ? null : Loc.L("Звонок в Корзине, но на сервере он останется") + ": " + serverProblem.Message;
    }

    /// <summary>
    /// Ctrl+Z: the last deleted call back from the Recycle Bin to where it was. The id of the call that is back, to
    /// select it, and the reason it is not (or a warning about its copy on the server), or null.
    /// </summary>
    public async Task<(string? RestoredId, string? Problem)> UndoTrashAsync()
    {
        if (!TrashBin.CanUndo)
        {
            return (null, null);
        }
        TrashedCall call;
        Exception? serverProblem;
        try
        {
            (call, serverProblem) = await Task.Run(TrashBin.Undo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, Loc.L("Не получилось вернуть звонок") + ": " + e.Message);
        }
        Changed?.Invoke(call.Id);
        return (call.Id, serverProblem is null ? null : Loc.L("Звонок вернулся, но сервер может удалить его копию") + ": " + serverProblem.Message);
    }

    private static bool HasServer(string dataDir)
    {
        var values = SettingsValues.Load(Path.Combine(dataDir, ".env"), detect: () => Assistant.None);
        return OwnServer.IsConfigured(values.ServerUrl, values.ServerPassword);
    }

    private string? Edit(CallRecord call, Action edit, string notFound)
    {
        if (IsEditLocked(call))
        {
            return Loc.L("Звонок сейчас записывается или расшифровывается");
        }
        try
        {
            edit();
        }
        catch (TranscriptEditException e)
        {
            return e.Failure == TranscriptEditFailure.BadName
                ? Loc.L("Имя не может быть пустым или содержать «:», «*», «[» и «]»")
                : notFound;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Loc.L("Не получилось сохранить расшифровку: %@", e.Message);
        }
        Edited(call);
        return null;
    }

    /// <summary>call.json participants follow the edited transcript; names stay as typed. Best effort.</summary>
    private void Edited(CallRecord call)
    {
        try
        {
            CallParticipants.Update(call.Folder, engine.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell.AppHost.Log(e);
        }
        Changed?.Invoke(null);
    }

    internal static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                      StringComparison.OrdinalIgnoreCase);
}
