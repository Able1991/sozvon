using System.Text.Json.Nodes;
using Sozvon.Core.Calls;
using Sozvon.Core.Engine;
using Sozvon.Core.Settings;

namespace Sozvon.Core.Tests;

/// <summary>"Похоже, звонок на английском", as on the Mac (LanguageHintTests).</summary>
public sealed class LanguageHintTests : TempFolders
{
    private static JsonObject Hint(string extra = "") =>
        JsonNode.Parse($$"""{"language_hint": {"set": "ru", "heard": "en"}, "languages": "ru"{{extra}}}""")!.AsObject();

    [Fact]
    public void ReadsTheHint() => Assert.Equal(new LanguageHint(SpeechLanguage.Ru, SpeechLanguage.En), LanguageHint.From(Hint()));

    [Fact]
    public void NoHintWithoutTheKey() => Assert.Null(LanguageHint.From(JsonNode.Parse("""{"languages": "ru"}""")!.AsObject()));

    [Fact]
    public void DismissedHintIsGone() => Assert.Null(LanguageHint.From(Hint(""", "language_hint_dismissed": true""")));

    [Fact]
    public void LanguagesChangedAfterTheRunHideTheHint()
    {
        var both = Hint();
        both["languages"] = "ru,en";
        Assert.Null(LanguageHint.From(both));
        var any = Hint();
        any["languages"] = "auto";
        Assert.Null(LanguageHint.From(any));
    }

    [Fact]
    public void ACallWithoutLanguagesStillShowsIt()
    {
        var c = Hint();
        c.Remove("languages");
        Assert.NotNull(LanguageHint.From(c));
    }

    [Fact]
    public void BrokenValuesGiveNoHint()
    {
        Assert.Null(LanguageHint.From(JsonNode.Parse("""{"language_hint": {"set": "ru", "heard": "ru"}}""")!.AsObject()));
        Assert.Null(LanguageHint.From(JsonNode.Parse("""{"language_hint": {"set": "ru", "heard": "klingon"}}""")!.AsObject()));
        Assert.Null(LanguageHint.From(JsonNode.Parse("""{"language_hint": "en"}""")!.AsObject()));
        Assert.Null(LanguageHint.From(JsonNode.Parse("""{"language_hint": {"set": "auto", "heard": "en"}}""")!.AsObject()));
    }

    [Fact]
    public void AddingKeepsTheCanonicalOrder()
    {
        var h = new LanguageHint(SpeechLanguage.Ru, SpeechLanguage.En);
        Assert.Equal([SpeechLanguage.Ru, SpeechLanguage.En], h.Adding([SpeechLanguage.Ru]));
        Assert.Equal([SpeechLanguage.Ru, SpeechLanguage.En], h.Adding([]));
        Assert.Equal([SpeechLanguage.Ru, SpeechLanguage.En], new LanguageHint(SpeechLanguage.En, SpeechLanguage.Ru).Adding([SpeechLanguage.En]));
        Assert.Equal([SpeechLanguage.Ru, SpeechLanguage.En], h.Adding([SpeechLanguage.Ru, SpeechLanguage.En]));
    }

    [Fact]
    public void DismissWritesTheFlag()
    {
        var dir = Path.Combine(Calls, "2026-12-07 10-00 · звонок");
        Directory.CreateDirectory(dir);
        File.WriteAllText(CallFile.PathIn(dir), Hint().ToJsonString());
        Assert.True(LanguageHint.Dismiss(dir));
        Assert.Null(LanguageHint.From(CallFile.Read(dir)));
        Assert.True(CallFile.Read(dir)["language_hint_dismissed"]!.GetValue<bool>());
    }

    [Fact]
    public void TheCallCarriesIt()
    {
        var dir = Path.Combine(Calls, "2026-12-07 10-00 · звонок");
        Directory.CreateDirectory(dir);
        File.WriteAllText(CallFile.PathIn(dir), Hint().ToJsonString());
        Assert.Equal(SpeechLanguage.En, Call.Load(dir)?.LanguageHint?.Heard);
    }

    [Fact]
    public void TheReadyNotificationSaysIt()
    {
        var dir = Path.Combine(Calls, "2026-12-07 10-00 · звонок");
        Directory.CreateDirectory(dir);
        File.WriteAllText(CallFile.PathIn(dir), Hint(""", "status": "done" """).ToJsonString());
        File.WriteAllText(Path.Combine(dir, "transcript.md"), "text");
        var notice = RunReport.For(new CallRunFinished(dir, ProcessingKind.Transcribe, new RunOutcome.Ok(), Stopped: false),
            (key, args) => args.Length == 0 ? key : key + "|" + string.Join("|", args))!;
        Assert.Equal("Расшифровка готова", notice.Title);
        Assert.Equal("%@. Похоже, звонок %@|2026-12-07 10-00 · звонок|на английском", notice.Message);
    }
}
