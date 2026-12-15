using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SlideDisplayTests
{
    internal static PlaybackSession SkipCenter()
    {
        var chart = SimaiParser.ParseChart("(120)1-5[0.5##0.12],E", first: 1);
        return new PlaybackSession(chart, PlayMode.Algorithm,
        [
            new(1.53, InputChannel.Touch, "A1", true),
            new(1.55, InputChannel.Touch, "B1", true),
            new(1.57, InputChannel.Touch, "B1", false),
            new(1.60, InputChannel.Touch, "B5", true),
            new(1.608, InputChannel.Touch, "A5", true)
        ]);
    }

    [Fact]
    public void SkippingCenterClearsTheTailAcrossFramesWithoutDelayingJudgement()
    {
        var session = SkipCenter();
        var note = session.Chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var path = note.SlidePath!;
        int Count() => path.VisibleArrows(session.GetSlideDisplayProgress(note)).Count();
        session.Advance(1.599);
        var before = Count();
        session.Advance(1.614);
        var result = session.GetResult(note)!;
        Assert.Equal(AchievementGrade.Perfect, result.Grade);
        Assert.Equal(1.6125, result.Time, 8);
        Assert.Equal(1, session.GetSlideProgress(note));
        var during = Count();
        Assert.InRange(during, 1, before - 1);
        var displayed = session.GetSlideDisplayProgress(note);
        session.Advance(1.622);
        Assert.InRange(Count(), 1, during - 1);
        session.Advance(result.Time + NoteMotion.SlideClearTime);
        Assert.Equal(0, Count());
        session.Seek(1.614);
        Assert.Equal(displayed, session.GetSlideDisplayProgress(note), 10);
        Assert.Equal(result, session.GetResult(note));
        session.Seek(1.52);
        Assert.Equal(0, session.GetSlideDisplayProgress(note));
        Assert.Equal(path.Branches[0].Count - 2, Count());
    }

    [Fact]
    public void EarlyFinishKeepsTheMovingStarAndFadesItAtTheTail()
    {
        var session = SkipCenter();
        var note = session.Chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var result = new PlaybackEvent(PlaybackEventKind.Perfect, note, 1.56) { DifferenceSeconds = -.04 };
        var start = NoteMotion.SlideStarProgress(note, result.Time, result);
        Assert.Equal(.5, start, 8);
        Assert.InRange(NoteMotion.SlideStarProgress(note, 1.58, result), start + .1, 1);
        Assert.InRange(NoteMotion.SlideExitAlpha(1.58, result), .1, .99);
        Assert.Equal(1, NoteMotion.SlideStarProgress(note, 1.595, result));
        Assert.Equal(0, NoteMotion.SlideExitAlpha(1.595, result));
    }

    [Fact]
    public void ConnectedArrowsUsePrefabPositionsAndNoExtraJoint()
    {
        var chart = SimaiParser.ParseChart("(120)1-3[0.5##0.25]-7[1],E", first: 1);
        var note = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var path = note.SlidePath!;
        var arrows = path.VisibleArrows(0).ToArray();
        Assert.Equal(path.Branches[0].Count - 3, arrows.Length);
        Assert.DoesNotContain(arrows, a => a.Position.DistanceTo(SlidePath.ButtonPosition(3)) < 1e-7);
        var auto = new PlaybackSession(chart, PlayMode.AutoPlay);
        auto.Advance(1.75);
        Assert.Equal(auto.GetSlideProgress(note), auto.GetSlideDisplayProgress(note));
        var rest = path.VisibleArrows(auto.GetSlideDisplayProgress(note)).ToArray();
        Assert.Equal(SlidePathSamples.Get("line5").Count, rest.Length);
        Assert.Equal(arrows[^1], rest[^1]);
    }

    [Fact]
    public void UnplayedWifiBranchesKeepTheirArrowsAndTimeoutDoesNotFakeCompletion()
    {
        var chart = SimaiParser.ParseChart("(120)1w5[4:1],E", first: 1);
        var note = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var session = new PlaybackSession(chart, PlayMode.Algorithm,
            [new(1.5, InputChannel.Touch, "B1", true), new(1.6, InputChannel.Touch, "C", true)]);
        session.Advance(1.8);
        Assert.True(session.GetSlideProgress(note) > 0);
        Assert.Equal(0, session.GetSlideDisplayProgress(note));
        session.Advance(session.FinishTime);
        Assert.Equal(AchievementGrade.Miss, session.GetResult(note)!.Grade);
        Assert.Equal(0, session.GetSlideDisplayProgress(note));
    }
}
