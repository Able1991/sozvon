namespace Sozvon.Core.Settings;

/// <summary>The assistant that writes summaries (.env <c>SOZVON_LLM</c>).</summary>
public enum Assistant { Claude, Codex, Cursor, OpenCode, None }

public static class Assistants
{
    public static string Key(this Assistant a) => a.ToString().ToLowerInvariant();

    public static Assistant? FromKey(string? key) => key switch
    {
        "claude" => Assistant.Claude,
        "codex" => Assistant.Codex,
        "cursor" => Assistant.Cursor,
        "opencode" => Assistant.OpenCode,
        "none" => Assistant.None,
        _ => null,
    };

    /// <summary>Claude when its command line tool is installed: on Windows the engine picks no other assistant by itself.</summary>
    public static Assistant Detect()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Append(Path.Combine(home, ".local", "bin"));
        var found = folders.Any(f => File.Exists(Path.Combine(f, "claude.exe")) || File.Exists(Path.Combine(f, "claude.cmd")));
        return found ? Assistant.Claude : Assistant.None;
    }
}

/// <summary>Spoken language of a call.</summary>
public enum SpeechLanguage { Ru, En, Uk, De, Es, Auto }

public static class SpeechLanguages
{
    /// <summary>Real languages, in the canonical order, without "detect automatically".</summary>
    public static readonly IReadOnlyList<SpeechLanguage> Real =
        [SpeechLanguage.Ru, SpeechLanguage.En, SpeechLanguage.Uk, SpeechLanguage.De, SpeechLanguage.Es];

    public static string Code(this SpeechLanguage l) => l.ToString().ToLowerInvariant();

    /// <summary>"ru,en" becomes [Ru, En]; "auto" or empty becomes an empty list, which means any language.</summary>
    public static List<SpeechLanguage> Parse(string text) =>
        text.Split(',', StringSplitOptions.TrimEntries)
            .SelectMany(code => Real.Where(l => l.Code() == code))
            .ToList();

    public static string Serialize(IReadOnlyCollection<SpeechLanguage> list) =>
        list.Count == 0 ? "auto" : string.Join(',', list.Select(Code));

    /// <summary>The languages after clicking one in a checklist; Auto clears the list.</summary>
    public static List<SpeechLanguage> Toggling(SpeechLanguage language, IReadOnlyCollection<SpeechLanguage> list)
    {
        if (language == SpeechLanguage.Auto) return [];
        var picked = list.Contains(language) ? list.Where(l => l != language).ToList() : list.Append(language).ToList();
        return Real.Where(picked.Contains).ToList();
    }
}

/// <summary>Speech recognition model. Keys match engine/models.json.</summary>
public enum WhisperModel { Turbo, Large, Small, GigaAm, GigaAmMulti, Parakeet }

public static class WhisperModels
{
    public static string Key(this WhisperModel m) => m switch
    {
        WhisperModel.Turbo => "turbo",
        WhisperModel.Large => "large-v3",
        WhisperModel.Small => "small",
        WhisperModel.GigaAm => "gigaam",
        WhisperModel.GigaAmMulti => "gigaam-multi",
        WhisperModel.Parakeet => "parakeet",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    public static WhisperModel? FromKey(string? key) =>
        Enum.GetValues<WhisperModel>().Where(m => m.Key() == key).Cast<WhisperModel?>().FirstOrDefault();

    public static string Folder(this WhisperModel m) => m switch
    {
        WhisperModel.Turbo => "whisper-large-v3-turbo",
        WhisperModel.Large => "whisper-large-v3",
        WhisperModel.Small => "whisper-small",
        WhisperModel.GigaAm => "gigaam-v3-onnx",
        WhisperModel.GigaAmMulti => "gigaam-multilingual-v2-onnx",
        WhisperModel.Parakeet => "parakeet-tdt-0.6b-v3-onnx",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    public static string Title(this WhisperModel m) => m switch
    {
        WhisperModel.Turbo => "Whisper Turbo",
        WhisperModel.Large => "Whisper Large v3",
        WhisperModel.Small => "Whisper Small",
        WhisperModel.GigaAm => "GigaAM v3",
        WhisperModel.GigaAmMulti => "GigaAM Multilingual v2",
        _ => "Parakeet v3",
    };

    /// <summary>The name without "Whisper" and GigaAM's and Parakeet's version: "Turbo", "GigaAM".</summary>
    public static string ShortTitle(this WhisperModel m) => m switch
    {
        WhisperModel.GigaAm => "GigaAM",
        WhisperModel.GigaAmMulti => "GigaAM Multilingual",
        WhisperModel.Parakeet => "Parakeet",
        _ => m.Title().Replace("Whisper ", "", StringComparison.Ordinal),
    };

    /// <summary>Models without Whisper prompting need the voice activity model next to them.</summary>
    public static bool SupportsPrompt(this WhisperModel m) => m is WhisperModel.Turbo or WhisperModel.Large or WhisperModel.Small;

    /// <summary>Whisper detects languages; the onnx models (GigaAM, Parakeet) can't.</summary>
    public static bool IsWhisper(this WhisperModel m) => m.SupportsPrompt();

    /// <summary>
    /// The model for Russian tracks, as the engine decides it (models.ru_model): only after a Whisper main model, whose
    /// language detection sorts the tracks, and only GigaAM or Parakeet.
    /// </summary>
    public static WhisperModel? RuModel(WhisperModel main, WhisperModel? ru) =>
        ru is { } r && r != main && main.IsWhisper() && !r.IsWhisper() ? r : null;

    /// <summary>
    /// Which model "Auto" means for a call in <paramref name="languages"/> (empty: any): Russian alone goes to the Russian
    /// model, no Russian stays on the main one, several languages are sorted per track (null: by language).
    /// </summary>
    public static WhisperModel? Auto(IReadOnlyCollection<SpeechLanguage> languages, WhisperModel main, WhisperModel? ru)
    {
        if (RuModel(main, ru) is not { } russian) return main;
        if (languages.Count == 1 && languages.Contains(SpeechLanguage.Ru)) return russian;
        if (languages.Count > 0 && !languages.Contains(SpeechLanguage.Ru)) return main;
        return null;
    }

    /// <summary>
    /// "Авто: GigaAM v3", or both models when the tracks are sorted by language, by their short names so the line fits the
    /// call window: "Авто: GigaAM для русского, Turbo для остального".
    /// </summary>
    public static string AutoTitle(IReadOnlyCollection<SpeechLanguage> languages, WhisperModel main, WhisperModel? ru, Func<string, object[], string> l) =>
        Auto(languages, main, ru) is { } model
            ? l("Авто: %@", [model.Title()])
            : l("Авто: %@ для русского, %@ для остального", [RuModel(main, ru)!.Value.ShortTitle(), main.ShortTitle()]);

    /// <summary>The models a run with these settings needs that are not on disk: the main one, then the Russian one.</summary>
    public static List<WhisperModel> Missing(string dataFolder, WhisperModel main, WhisperModel? ru) =>
        new[] { main, RuModel(main, ru) }.OfType<WhisperModel>().Where(m => !m.IsDownloaded(dataFolder)).ToList();

    public static bool IsDownloaded(this WhisperModel m, string dataFolder)
    {
        var models = Path.Combine(dataFolder, "models");
        if (!File.Exists(Path.Combine(models, m.Folder(), ".complete"))) return false;
        return m.SupportsPrompt() || File.Exists(Path.Combine(models, "silero-vad-onnx", ".complete"));
    }
}
