using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class ScorePanelTests
{
    [AvaloniaFact]
    public void ScoreFollowsFinalGradesWhenSeekingAndChangingModes()
    {
        var sample = TestFiles.Sample("Gameplay");
        var chart = SimaiParser.LoadSong(sample).Charts.Single();
        var log = InputLog.Load(Path.Combine(sample, "inputs.json"));
        var replay = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        var score = new ScorePanel();
        string? Text(string name) => score.FindControl<TextBlock>(name)!.Text;

        replay.Seek(replay.FinishTime);
        score.Update(replay);
        Assert.Equal("21 / 21 NOTES", Text("NoteProgressText"));
        Assert.Equal("44 / 63", Text("DxScoreText"));
        Assert.Equal("81.0441%", Text("AchievementText"));
        Assert.Equal("FAST 1 · LATE 4", Text("PlayfieldTiming"));
        Assert.Equal("13", Text("CriticalPerfectText"));
        Assert.Equal("2", Text("PerfectText"));
        Assert.Equal("1", Text("GreatText"));
        Assert.Equal("2", Text("GoodText"));
        Assert.Equal("3", Text("MissText"));

        var auto = new PlaybackSession(chart, PlayMode.AutoPlay);
        auto.Seek(auto.FinishTime);
        score.Update(auto);
        Assert.Equal("21", Text("CriticalPerfectText"));
        Assert.Equal("63 / 63", Text("DxScoreText"));
        foreach (var name in new[] { "PerfectText", "GreatText", "GoodText", "MissText" })
            Assert.Equal("0", Text(name));
        auto.Seek(0);
        score.Update(auto);
        Assert.Equal("0", Text("CriticalPerfectText"));
        Assert.Equal("0 / 21 NOTES", Text("NoteProgressText"));
    }
}
