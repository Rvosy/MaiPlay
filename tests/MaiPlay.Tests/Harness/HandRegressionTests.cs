using System.Text.Json;
using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HandRegressionTests
{
    [Fact]
    public void IncludedCasesRoundTripThroughThePlayerLogAndStaySolved()
    {
        using var temp = new TemporaryDirectory();
        var baseline = Path.Combine(temp.Path, "before");
        var output = Path.Combine(temp.Path, "after");
        Assert.Equal(0, GameplayHarness.Main(["--baseline", Path.Combine(AppContext.BaseDirectory, "HandRegression", "samples.json"),
            TestFiles.Sample(""), baseline]));
        Assert.Equal(0, GameplayHarness.Main(["--regress", baseline, output]));
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "report.json")));
        var report = json.RootElement;
        var charts = report.GetProperty("charts");
        Assert.Equal(5, charts.GetArrayLength());
        Assert.Equal(charts.GetArrayLength(), report.GetProperty("solved").GetInt32());
        Assert.Equal(0, report.GetProperty("changedNotes").GetInt32());
        Assert.All(charts.EnumerateArray(), chart => Assert.Equal("无变化", chart.GetProperty("status").GetString()));
        Assert.NotNull(InputLog.Load(Path.Combine(output, "HandReplay-4", "hands.json")).HandReplay);
    }

    [Fact]
    public void RegressionChecksAlreadySolvedChartsAndRejectsMismatchedEvidence()
    {
        using var temp = new TemporaryDirectory();
        var root = temp.Path;
        var file = Path.Combine(temp.Directory.CreateSubdirectory("000001_Song").FullName, "maidata.txt");
        var suite = Path.Combine(root, "suite.json");
        var baseline = Path.Combine(root, "before");
        File.WriteAllText(file, "&title=Song\n&first=1\n&inote_5=(120){4}1,1,E");
        File.WriteAllText(suite, """[{"song":"000001","difficulty":5}]""");
        Assert.Equal(0, GameplayHarness.Main(["--baseline", suite, root, baseline]));
        Assert.Equal(1, GameplayHarness.Main(["--regress", baseline, baseline]));
        var snapshot = Path.Combine(baseline, "000001-5", "snapshot.json");
        var original = File.ReadAllText(snapshot);
        File.WriteAllText(suite, """
            [{"song":"000001","difficulty":5,"checks":[{"kind":"Alternating","first":0,"last":1}]}]
            """);
        var failed = Path.Combine(root, "failed");
        Assert.Equal(2, GameplayHarness.Main(["--regress", baseline, failed]));
        Assert.Contains("逐音交互", File.ReadAllText(Path.Combine(failed, "report.md")));
        Assert.Equal(original, File.ReadAllText(snapshot));

        File.AppendAllText(file, "\n&artist=changed");
        var changed = Path.Combine(root, "changed");
        Assert.Equal(1, GameplayHarness.Main(["--regress", baseline, changed]));
        Assert.Contains("源文件指纹", File.ReadAllText(Path.Combine(changed, "report.md")));
        Assert.Equal(1, GameplayHarness.Main(["--regress", changed, Path.Combine(root, "invalid")]));
        File.WriteAllText(suite, "[]");
        Assert.Equal(1, GameplayHarness.Main(["--baseline", suite, root, Path.Combine(root, "empty")]));
    }

    [Fact]
    public void HigherScoreCannotHideAnIndividualLossOrMovedGap()
    {
        var before = Sample();
        var after = Sample();
        before.Notes[0] = before.Notes[0] with { Grade = AchievementGrade.Miss, Gap = true };
        before = before with { Summary = before.Summary with { IsSolved = false, IsExecutable = false, DXScore = 6, Gaps = 1 } };
        after.Notes[1] = after.Notes[1] with { Grade = AchievementGrade.FastPerfect2nd, Gap = true };
        after = after with { Summary = after.Summary with { IsSolved = false, IsExecutable = false, DXScore = 8, Gaps = 1 } };
        var result = HandComparison.Compare(new("sample", 4), before, after, "");
        Assert.NotEmpty(result.Failures);
        Assert.True(result.Notes[0].Improved);
        var drop = Assert.Single(result.Notes, n => n.Regressed);
        Assert.Equal(1, drop.Id);
        Assert.Contains("Critical Perfect", drop.Before);
        Assert.Contains("缺口", drop.Changes);
    }

    [Fact]
    public void AlternativeHandsStayVisibleWithoutPinningTheStartingSide()
    {
        var before = Sample();
        var after = Sample();
        var item = new HandCase("sample", 4, [new(HandCheckKind.Alternating, 0, 2)]);
        for (var i = 0; i < after.Notes.Length; i++)
        {
            var stroke = after.Notes[i].Strokes[0];
            after.Notes[i].Strokes[0] = stroke with { Hand = stroke.Hand == HandSide.Left ? HandSide.Right : HandSide.Left };
        }
        var change = HandComparison.Compare(item, before, after, "");
        Assert.Empty(change.Failures);
        Assert.Equal(1, change.ChangedSections);
        Assert.Equal(3, change.Notes.Length);
        Assert.All(change.Notes, n => Assert.Contains("分手", n.Changes));
        after.Notes[1].Strokes[0] = after.Notes[1].Strokes[0] with { Hand = HandSide.Right };
        Assert.NotEmpty(HandComparison.Compare(item, before, after, "").Failures);
    }

    [Fact]
    public void SweepsSharedContactsAndTimingHaveSeparateExplanations()
    {
        var before = Sample();
        var after = Sample();
        var stroke = after.Notes[0].Strokes[0];
        after.Notes[0].Strokes[0] = stroke with { Start = stroke.Start + PlaybackSession.LogicStep * 2 };
        after.Notes[1].Strokes[0] = after.Notes[1].Strokes[0] with
            { Hand = HandSide.Left, Technique = HandTechnique.Rotation, SweepFromNoteId = 0 };
        after.Notes[2] = after.Notes[2] with { CoveredBy = [1], Strokes = [] };
        var change = HandComparison.Compare(new("sample", 4), before, after, "");
        Assert.Empty(change.Failures);
        Assert.False(change.Notes[0].TechniqueChanged);
        Assert.Contains("扫键", change.Notes[1].Changes);
        Assert.Contains("覆盖", change.Notes[2].Changes);
        Assert.Contains("带到", change.Notes[2].After);
        Assert.Empty(change.Issues);
    }

    [Fact]
    public void SlideRelayAndSeparateContactChangesAreLocatedEvenAtEqualScores()
    {
        var original = Sample();
        var candidate = Sample();
        var continuous = new SlideConnectionOutcome(0, 1, 1, HandSide.Left, HandSide.Left, 0, 0, 0);
        original.Notes[1] = original.Notes[1] with { Kind = NoteKind.Slide, Connection = continuous };
        candidate.Notes[1] = candidate.Notes[1] with
        {
            Kind = NoteKind.Slide,
            Connection = continuous with { NextHand = HandSide.Right, ContactGapSeconds = .02 }
        };
        var c = HandComparison.Compare(new("sample", 4), original, candidate, "");
        Assert.Empty(c.Failures);
        var note = Assert.Single(c.Notes);
        Assert.Contains("一笔画", note.Before);
        Assert.Contains("换手", note.After);
        Assert.Contains("接星", note.Changes);
        Assert.Contains("时机", note.Changes);
        var run = new HandRun(1, "suite.json", "charts", InputLog.CurrentRuleVersion, new string('a', 64),
            7000, 45, 230, [new("sample", 4)], []);
        var report = new HandReport(run, new string('b', 64), "before", [c]);
        var markdown = report.Markdown("after");
        Assert.Contains("#1", markdown);
        Assert.Contains("换手", markdown);
        Assert.Contains("--preview-name 基线", markdown);
        Assert.Contains("--preview-name 当前", markdown);
    }

    [Fact]
    public void ASharedPalmRequiresTheCorrectCoveredNotesAndSwitchesHandsByPair()
    {
        var taps = Sample().Notes;
        var notes = Enumerable.Range(0, 4).Select(i => taps[0] with { Id = i, Time = i * .04 }).ToArray();
        for (var i = 0; i < 4; i += 2)
        {
            notes[i] = notes[i] with
            {
                Strokes = [new(i, i == 0 ? HandSide.Right : HandSide.Left, i * .04, i * .04 + .06,
                    InputChannel.Touch, HandTechnique.Strike, null, "对拍")]
            };
            notes[i + 1] = notes[i + 1] with { Strokes = [], CoveredBy = [i] };
        }
        var check = new HandCheck(HandCheckKind.PalmPairs, 0, 3);
        Assert.True(check.Matches(notes));
        notes[3] = notes[3] with { CoveredBy = [0] };
        Assert.False(check.Matches(notes));
    }

    [Fact]
    public void EqualGradesStillExposeOverSpeedAndSeparatePoseWarnings()
    {
        var before = Sample();
        var after = before with { Summary = before.Summary with { OverlapSamples = 4, FirstOverlapSample = 240 } };
        var item = new HandCase("sample", 4);
        var changed = HandComparison.Compare(item, before, after, "");
        Assert.Empty(changed.Failures);
        Assert.True(changed.MotionChanged);
        after = after with { Summary = after.Summary with
        {
            IsExecutable = false, IsSolved = false, Movement = before.Summary.Movement with { SpeedLimitViolations = 1 }
        } };
        var regression = HandComparison.Compare(item, before, after, "");
        Assert.Contains("已解变未解", regression.Failures);
        Assert.Contains("超速段增加", regression.Failures);
    }

    [Theory]
    [InlineData("1,2,3,4", "0.08")]
    [InlineData("8,7,6,5", "0.08")]
    [InlineData("3,4,5,6", "0.075")]
    [InlineData("6,5,4,3", "0.075")]
    public void SweepDependsOnThePatternAndNotSongMetadata(string keys, string step)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}{keys},E", first: 1.003, title: "A", difficulty: 4, level: "10");
        var first = HumanPlanner.Plan(chart);
        var other = HumanPlanner.Plan(chart with { Title = "B", Designer = "C", Artist = "D", Difficulty = 6, Level = "15" });
        Assert.True(first.IsSolved && other.IsSolved);
        Assert.Equal(3, first.Strokes.Count(s => s.SweepFromNoteId != null));
        Assert.Equal(new HandReplay(first.Tracks).Events.ToArray(), new HandReplay(other.Tracks).Events.ToArray());
    }

    private static HandSnapshot Sample()
    {
        var notes = Enumerable.Range(0, 3).Select(i => new NoteSnapshot(i, NoteKind.Tap, i, (i + 1).ToString(),
            AchievementGrade.Perfect, "", 0, false, [new(i, i == 1 ? HandSide.Right : HandSide.Left,
                i, i + .025, InputChannel.Button, HandTechnique.Strike, null, "指尖")], [], null)).ToArray();
        return new("sample-4", "Sample", "fixture",
            new(true, true, 3, 9, 100, 0, 1, new(1, 1, 1, 0, 0, 0, 0, 1, 1), 0, null), notes);
    }
}
