using Sozvon.Core.Updates;

namespace Sozvon.Core.Tests;

/// <summary>The update rules, as the Mac's UpdatesTests.</summary>
public sealed class AppUpdatesTests
{
    [Theory]
    [InlineData("0.1.10", "0.1.9", true)]
    [InlineData("0.10.1", "0.9.3", true)]
    [InlineData("v0.2.0", "0.1.99", true)]
    [InlineData("0.1.9", "0.1.9", false)]
    [InlineData("0.1.9-abc123", "0.1.9", false)]
    [InlineData("0.1.9", "0.1.10", false)]
    [InlineData("1.0", "0.9.9", true)]
    public void Newer(string a, string b, bool newer) => Assert.Equal(newer, AppUpdates.IsNewer(a, b));

    [Fact]
    public void InstallsOnlyWhenNothingGoesOn()
    {
        Assert.True(AppUpdates.CanInstallQuietly(new UpdateActivity()));
        Assert.False(AppUpdates.CanInstallQuietly(new UpdateActivity(Recording: true)));
        Assert.False(AppUpdates.CanInstallQuietly(new UpdateActivity(Processing: true)));
        Assert.False(AppUpdates.CanInstallQuietly(new UpdateActivity(InCall: true)));
        Assert.False(AppUpdates.CanInstallQuietly(new UpdateActivity(WindowOpen: true)));
        Assert.False(AppUpdates.CanInstallQuietly(new UpdateActivity(SettingUp: true)));
    }

    [Fact]
    public void CheckNowOnlyWithoutARecordingOrATranscription()
    {
        Assert.True(AppUpdates.CanCheckNow(new UpdateActivity(WindowOpen: true, InCall: true)));
        Assert.False(AppUpdates.CanCheckNow(new UpdateActivity(Recording: true)));
        Assert.False(AppUpdates.CanCheckNow(new UpdateActivity(Processing: true)));
    }

    [Fact]
    public void OnceADay()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        Assert.True(AppUpdates.IsDue(null, now));
        Assert.False(AppUpdates.IsDue(now.AddHours(-23), now));
        Assert.True(AppUpdates.IsDue(now.AddHours(-24), now));
        Assert.True(AppUpdates.IsDue(now.AddDays(3), now)); // the clock went back
    }

    [Fact]
    public void UpdatedFromAnOlderVersionOnly()
    {
        Assert.Equal("0.1.8", AppUpdates.UpdatedFrom("0.1.9", "0.1.8"));
        Assert.Null(AppUpdates.UpdatedFrom("0.1.9", null));
        Assert.Null(AppUpdates.UpdatedFrom("0.1.9", "0.1.9"));
        Assert.Null(AppUpdates.UpdatedFrom("0.1.8", "0.1.9"));
    }

    [Fact]
    public void NotesLink() =>
        Assert.Equal("https://github.com/Able1991/sozvon/releases/tag/v0.1.9", AppUpdates.NotesUrl("0.1.9"));
}
