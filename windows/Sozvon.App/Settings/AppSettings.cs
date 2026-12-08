using CommunityToolkit.Mvvm.ComponentModel;
using Sozvon.Core.Settings;

namespace Sozvon.App.Settings;

public enum AppTheme { System, Light, Dark }

public enum AppLanguage { System, Russian, English }

/// <summary>
/// Everything in Settings, one property per row. A *Choice property is null until the user changes that row, and then
/// overrides the wizard's .env (<see cref="EngineSettings"/>). Rows marked "not connected" in the page are only stored.
/// </summary>
public sealed partial class AppSettings : ObservableObject
{
    [ObservableProperty] public partial AppTheme Theme { get; set; }
    [ObservableProperty] public partial AppLanguage Language { get; set; }
    [ObservableProperty] public partial string DisplayName { get; set; } = "";

    [ObservableProperty] public partial bool FloatingPanel { get; set; } = true;

    /// <summary>"Quiet icon while recording", as on the Mac: the ordinary tray icon instead of the red one.</summary>
    [ObservableProperty] public partial bool QuietRecordingIcon { get; set; }
    [ObservableProperty] public partial int? CapsuleX { get; set; }
    [ObservableProperty] public partial int? CapsuleY { get; set; }
    /// <summary>
    /// "Show the panel when not recording", on by default as on the Mac. A new name: the old PanelWhenIdle was only stored,
    /// off, in every settings.json, and must not hide the capsule now that the row works.
    /// </summary>
    [ObservableProperty] public partial bool CapsuleWhenIdle { get; set; } = true;
    [ObservableProperty] public partial int CallStartAction { get; set; }
    [ObservableProperty] public partial bool StopAfterCall { get; set; }
    [ObservableProperty] public partial bool RemindToSay { get; set; }
    [ObservableProperty] public partial bool WarnOnSilence { get; set; } = true;
    [ObservableProperty] public partial bool PlaySounds { get; set; } = true;
    [ObservableProperty] public partial bool TranscribeWhenClear { get; set; } = true;
    [ObservableProperty] public partial int AudioRetention { get; set; }

    /// <summary>The folder the phone's recordings arrive in; empty: none is watched.</summary>
    [ObservableProperty] public partial string PhoneFolder { get; set; } = "";

    [ObservableProperty] public partial WhisperModel? SpeechModelChoice { get; set; }
    [ObservableProperty] public partial string? CallLanguagesChoice { get; set; }
    [ObservableProperty] public partial bool? LanguageSwitchingChoice { get; set; }
    [ObservableProperty] public partial bool LowPriority { get; set; } = true;

    [ObservableProperty] public partial Assistant? SummaryAssistantChoice { get; set; }
    /// <summary>«Обновлять автоматически», as on the Mac: download a new version and install it in a quiet moment; off: only say it is there.</summary>
    [ObservableProperty] public partial bool AutoUpdate { get; set; } = true;

    /// <summary>When the app last looked for a new version (the once-a-day check).</summary>
    [ObservableProperty] public partial DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>The version that ran last: after an update, «Sozvon обновлён до …» once.</summary>
    [ObservableProperty] public partial string LastRunVersion { get; set; } = "";

    /// <summary>The project of the last transcribed call: the form starts with it.</summary>
    [ObservableProperty] public partial string LastProject { get; set; } = "";
}
