namespace Sozvon.Core.Updates;

/// <summary>
/// The rules of app updates, as the Mac's Updates.swift: which version is newer, when a downloaded update may restart
/// Sozvon, when "Check for updates" may, and the once-a-day check.
/// </summary>
public static class AppUpdates
{
    public const string Repository = "https://github.com/Able1991/sozvon";

    /// <summary>Velopack's channel of the Windows build: the feed file is releases.win.json in a GitHub release.</summary>
    public const string Channel = "win";

    /// <summary>How often the app looks for a new version by itself.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    /// <summary>One version's release notes.</summary>
    public static string NotesUrl(string version) => $"{Repository}/releases/tag/v{version.TrimStart('v')}";

    /// <summary>Whether version a is newer than b: "0.10.1" &gt; "0.9.3". Non-numeric suffixes (a build hash) are ignored.</summary>
    public static bool IsNewer(string a, string b)
    {
        static int[] Parts(string s) => s.Trim().TrimStart('v').Split('.')
            .Select(p => int.TryParse(new string(p.TakeWhile(char.IsAsciiDigit).ToArray()), out var n) ? n : 0).ToArray();
        var x = Parts(a);
        var y = Parts(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var l = i < x.Length ? x[i] : 0;
            var r = i < y.Length ? y[i] : 0;
            if (l != r) return l > r;
        }
        return false;
    }

    /// <summary>
    /// A downloaded update restarts Sozvon for a few seconds: only when nothing is going on. No recording or transcription
    /// (an engine update counts), no call holding the microphone (Record may be pressed any moment), no open window (the
    /// user is reading or editing), no setup wizard.
    /// </summary>
    public static bool CanInstallQuietly(UpdateActivity a) => !(a.Recording || a.Processing || a.InCall || a.WindowOpen || a.SettingUp);

    /// <summary>"Check for updates" may install right away: never during a recording or a transcription.</summary>
    public static bool CanCheckNow(UpdateActivity a) => !(a.Recording || a.Processing);

    /// <summary>The daily check is due: never checked, a day has passed, or the clock went back.</summary>
    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset now) =>
        lastCheck is not { } last || now - last >= CheckEvery || last > now;

    /// <summary>
    /// At launch: the version Sozvon was just updated from, or null (first run, the same version, an older build). The
    /// caller stores <paramref name="current"/> as the last run version.
    /// </summary>
    public static string? UpdatedFrom(string current, string? lastRun) =>
        lastRun is { Length: > 0 } last && IsNewer(current, last) ? last : null;
}

/// <summary>What Sozvon is doing right now, for the install rule.</summary>
public sealed record UpdateActivity(bool Recording = false, bool Processing = false, bool InCall = false, bool WindowOpen = false, bool SettingUp = false);
