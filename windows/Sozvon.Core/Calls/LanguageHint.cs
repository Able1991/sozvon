using System.Text.Json.Nodes;
using Sozvon.Core.Foundation;
using Sozvon.Core.Settings;

namespace Sozvon.Core.Calls;

/// <summary>
/// One language was set for a call, but the engine heard another one (call.json <c>language_hint</c>, written by
/// <c>process_call.py</c> when only one language is allowed), as on the Mac (LanguageHint.swift). The call card offers to
/// transcribe it again with both, or to add the language to Settings.
/// </summary>
/// <param name="Set">The language the call was transcribed in.</param>
/// <param name="Heard">The language it sounded like.</param>
public sealed record LanguageHint(SpeechLanguage Set, SpeechLanguage Heard)
{
    public const string Key = "language_hint";

    /// <summary>"×" on the hint: never shown again for this call.</summary>
    public const string DismissedKey = "language_hint_dismissed";

    /// <summary>
    /// The hint of a call.json, or null: none written, dismissed, or the call's languages already include the heard one or
    /// detect any language (changed after the run, which a new run would act on).
    /// </summary>
    public static LanguageHint? From(JsonObject call)
    {
        if (call.Flag(DismissedKey) == true || call.Object(Key) is not { } o) return null;
        if (Language(o.Text("set")) is not { } set || Language(o.Text("heard")) is not { } heard || heard == set) return null;
        if (call.Text("languages") is { } raw)
        {
            var languages = SpeechLanguages.Parse(raw);
            if (languages.Count == 0 || languages.Contains(heard)) return null;
        }
        return new LanguageHint(set, heard);
    }

    /// <summary>The languages to transcribe the call again with: the ones it has plus the heard one, in the usual order.</summary>
    public IReadOnlyList<SpeechLanguage> Adding(IReadOnlyList<SpeechLanguage> languages)
    {
        IReadOnlyList<SpeechLanguage> start = languages.Count == 0 ? [Set] : languages;
        return start.Contains(Heard) ? start : SpeechLanguages.Toggling(Heard, start.ToList());
    }

    /// <summary>The hint goes away for this call: call.json <c>language_hint_dismissed</c>.</summary>
    public static bool Dismiss(string dir) => CallFile.Update(dir, c => c[DismissedKey] = true);

    /// <summary>"на английском": how the hint says what the call sounded like (a key of the text tables).</summary>
    public static string InKey(SpeechLanguage l) => l switch
    {
        SpeechLanguage.Ru => "на русском",
        SpeechLanguage.En => "на английском",
        SpeechLanguage.Uk => "на украинском",
        SpeechLanguage.De => "на немецком",
        SpeechLanguage.Es => "на испанском",
        _ => "",
    };

    /// <summary>"английский": a language inside a sentence (a key of the text tables).</summary>
    public static string LowerKey(SpeechLanguage l) => l switch
    {
        SpeechLanguage.Ru => "русский",
        SpeechLanguage.En => "английский",
        SpeechLanguage.Uk => "украинский",
        SpeechLanguage.De => "немецкий",
        SpeechLanguage.Es => "испанский",
        _ => "",
    };

    private static SpeechLanguage? Language(string? code) =>
        code is null ? null : SpeechLanguages.Real.Where(l => l.Code() == code).Cast<SpeechLanguage?>().FirstOrDefault();
}
