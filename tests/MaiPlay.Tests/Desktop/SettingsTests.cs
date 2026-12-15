using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class SettingsTests
{
    [AvaloniaFact]
    public async Task MalformedSettingsStayIntactThroughStartupAndShutdown()
    {
        using var profile = new DesktopProfile();
        const string original = """{"SoundVolume":0.33,"Camera":""";
        File.WriteAllText(profile.SettingsPath, original);
        var window = profile.Window;
        await window.InitializeAsync([]);
        Assert.NotNull(window.FindControl<GameView>("Playfield")!.Chart);
        var warning = window.FindControl<TextBlock>("SettingsStatus")!;
        Assert.True(warning.IsVisible);
        Assert.Contains("settings.json", warning.Text);
        profile.Close();

        Assert.Equal(original, File.ReadAllText(profile.SettingsPath));
    }

    [Fact]
    public void FailedSaveKeepsTheLastReadableSettingsAndRemovesTemporaryFiles()
    {
        using var profile = new DesktopProfile();
        var settings = new AppSettings { MusicVolume = .25 };
        settings.Save();
        settings.MusicVolume = double.NaN;

        Assert.Throws<ArgumentException>(settings.Save);
        Assert.Equal(.25, AppSettings.Load().MusicVolume);
        Assert.Single(profile.Directory.GetFiles());
    }

    [Fact]
    public void FixedAssetsOverrideLegacyChoicesWithoutResettingVolume()
    {
        using var profile = new DesktopProfile();
        File.WriteAllText(profile.SettingsPath,
            """{"SelectedSkin":"old.zip","SoundDirectory":"old","SoundVolume":0.33,"TapSpeed":8.5}""");
        var settings = AppSettings.Load();
        Assert.Equal(.33, settings.SoundVolume);
        Assert.Equal(8.5, settings.TapSpeed);
        Assert.Equal(0m, settings.VisualOffsetMs);
        Assert.True(settings.CelebrateEnding);
        Assert.True(settings.OpeningPracticeEnabled);
        Assert.Equal(4m, settings.OpeningPracticeSeconds);
        settings.OpeningPracticeEnabled = false;
        settings.OpeningPracticeSeconds = 3.5m;
        settings.CelebrateEnding = false;
        settings.VisualOffsetMs = -22.5m;
        settings.Save();
        Assert.False(AppSettings.Load().CelebrateEnding);
        Assert.False(AppSettings.Load().OpeningPracticeEnabled);
        Assert.Equal(3.5m, AppSettings.Load().OpeningPracticeSeconds);
        Assert.Equal(-22.5m, AppSettings.Load().VisualOffsetMs);
        var json = File.ReadAllText(profile.SettingsPath);
        Assert.DoesNotContain("SelectedSkin", json);
        Assert.DoesNotContain("SoundDirectory", json);
    }

    [Fact]
    public void LegacyCameraSettingsMigrateToIndependentViewLayouts()
    {
        using var profile = new DesktopProfile();
        var file = profile.SettingsPath;
        File.WriteAllText(file, """{"ThirdPerson":false}""");
        Assert.Equal(ViewLayout.Flat, AppSettings.Load().Layout);
        File.WriteAllText(file, """{"ThirdPerson":true}""");
        var migrated = AppSettings.Load();
        Assert.Equal(ViewLayout.ThirdPerson, migrated.Layout);
        migrated.Layout = ViewLayout.Dual;
        Assert.False(migrated.Camera.InsetPortrait);
        migrated.Camera.InsetPortrait = true;
        migrated.Camera.Portrait = false;
        migrated.Camera.Yaw = .8f;
        migrated.Save();
        var restored = AppSettings.Load();
        Assert.Equal(ViewLayout.Dual, restored.Layout);
        Assert.Equal(.8f, restored.Camera.Yaw);
        Assert.False(restored.Camera.Portrait);
        Assert.True(restored.Camera.InsetPortrait);
        Assert.DoesNotContain("ThirdPerson", File.ReadAllText(file));
    }
}
