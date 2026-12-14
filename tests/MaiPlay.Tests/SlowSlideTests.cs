using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class SlowSlideTests
{
    [Fact]
    public void SlowStraightSlideLeavesTheAxisFreeAndStartsFromTheLastMatchingButton()
    {
        var chart = SimaiParser.ParseChart("(120){#0.1}8-4[0.3##2.4],7,6,7,6,7,5,7,6,7,6,7,8,7,6,7,6,7,5,7,6,7,8,6,8,,,,3,E",
            first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        var last = plan.Strokes.Last(s => chart.Notes[s.NoteId] is { Kind: NoteKind.Tap, StartPosition: 8 });
        Assert.Equal(last.Hand, slide.Hand);
        Assert.InRange(slide.Start - last.End, PlaybackSession.LogicStep, .05);
        var path = chart.Notes[slide.NoteId].SlidePath!;
        Assert.True(plan.Replay.PoseAt(slide.Hand, slide.Start)!.Position.DistanceTo(path.PointAt(0)) < 1e-8);
        Assert.True(plan.Replay.PoseAt(slide.Hand, slide.End)!.Position.DistanceTo(path.PointAt(1)) < 1e-8);
        var axis = plan.Strokes.Where(s => s.NoteId is >= 6 and <= 20).ToArray();
        Assert.All(axis.Zip(axis.Skip(1)), pair => Assert.NotEqual(pair.First.Hand, pair.Second.Hand));
    }

    [Theory]
    [InlineData("6<4[4:4]V28[#1]V64[#1]", HandSide.Right)]
    [InlineData("3>5[4:4]V71[#1]V35[#1]", HandSide.Left)]
    public void GuardBothCenterHoldsWhileTheSlideWaitsAtItsLastTurn(string source, HandSide sweeping)
    {
        var chart = SimaiParser.ParseChart($"(90){{8}}{source},3b/7b,Ch[#2],,,,,,,,Cfh[#2],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var parts = plan.Strokes.Where(s => s.NoteId == slide.Id).ToArray();
        Assert.Equal(2, parts.Length);
        Assert.Equal(sweeping, parts[0].Hand);
        Assert.Equal(slide.SlideStartTime, parts[0].Start, 6);
        Assert.InRange(parts[0].End - parts[0].Start, 0, 1);
        Assert.True(parts[1].Start > slide.EndTime - .3);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(parts[0].End + 2 * PlaybackSession.LogicStep);
        var last = session.SlideTrace.Last(t => t.NoteId == slide.Id);
        Assert.Equal(slide.SlidePath!.Segments.Count - 1, last.Segment);
        Assert.Equal(2, last.RemainingAreas);
        session.Advance(parts[1].Start - PlaybackSession.LogicStep);
        Assert.Null(session.GetResult(slide));

        var motion = new PlayerMotion(plan.Replay);
        foreach (var n in chart.Notes.Where(n => n.Kind == NoteKind.TouchHold))
        {
            var hold = Assert.Single(plan.Strokes, s => s.NoteId == n.Id);
            var moving = Assert.Single(parts, s => s.Start < hold.End && s.End > hold.Start);
            Assert.NotEqual(hold.Hand, moving.Hand);
            Assert.True(hold.End - hold.Start > .95 * n.Duration);
            var edges = plan.Replay.Events.Where(e => e.Area == "C" &&
                plan.Replay.HandForSource(e.Source) == hold.Hand && e.Time >= hold.Start && e.Time <= hold.End).ToArray();
            Assert.True(edges is [{ IsDown: true }, { IsDown: false }]);
        }
        for (var t = slide.SlideStartTime - .1; t < slide.EndTime; t += PlaybackSession.LogicStep)
            Assert.False(PlayerMotion.Overlap(motion.At(t)), $"overlap at {t:F4}");
    }

    [Theory]
    [InlineData(1, 5, 7, 3)]
    [InlineData(8, 4, 2, 6)]
    public void OppositeSlidesCanLeaveTheLongerPrefixUntilAfterTheShortSlide(int a, int b, int from, int to)
    {
        var source = $"(165){{4}}{a}s{b}[8:13]/{b}s{a}[4:3],,,,,,{from}-{to}[8:1],,{b}/{from},E";
        var chart = SimaiParser.ParseChart(source, first: 16d / 11);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Source} {e.Grade}")));
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var quick = Assert.Single(plan.Strokes, s => s.NoteId == slides[1].Id);
        var longer = plan.Strokes.Where(s => s.NoteId == slides[0].Id).ToArray();
        Assert.True(quick.End <= longer[0].Start);
        Assert.True(longer[^1].End > slides[1].EndTime);
    }

    [Theory]
    [InlineData("1>1[1:2]")]
    [InlineData("8<8[1:2]")]
    [InlineData("3-7[1:2]")]
    [InlineData("8-4[4:4]")]
    [InlineData("4p8[1:2]")]
    [InlineData("2s6[1:2]")]
    [InlineData("1-3-6[1:3]")]
    [InlineData("8-6-3[1:3]")]
    public void PrepareReleaseRestAndResumeOnTheOriginalQueue(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{1}}{source},E", first: 1.001));
        Assert.True(plan.IsSolved);
        var slide = plan.Chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var actions = plan.Strokes.Where(s => s.NoteId == slide.Id).ToArray();
        Assert.Equal(2, actions.Length);
        var (sweep, tail) = (actions[0], actions[1]);
        Assert.Equal("slide-prepare", sweep.Method);
        Assert.Equal("slide-resume", tail.Method);
        Assert.Equal(slide.SlideStartTime, sweep.Start, 6);
        Assert.InRange(sweep.End - sweep.Start, 0, .75);
        Assert.True(tail.Start - sweep.End > 1);
        var middle = slide.SlideStartTime + slide.Duration / 2;
        var replay = new HandReplay(plan.Tracks);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, replay.Events);
        session.Advance(middle);
        var prepared = session.SlideTrace.Last(t => t.NoteId == slide.Id);
        Assert.Equal(slide.SlidePath!.Segments.Count - 1, prepared.Segment);
        Assert.InRange(prepared.RemainingAreas, 1, 2);
        Assert.InRange(session.GetSlideProgress(slide), .5, .999999);
        var waiting = replay.PoseAt(sweep.Hand, middle)!;
        Assert.Empty(waiting.Contacts);
        Assert.True(waiting.Position.Y > 0);
        Assert.True(waiting.Position.DistanceTo(replay.PoseAt(sweep.Hand, sweep.End)!.Position) > .15);
        session.Advance(tail.Start - PlaybackSession.LogicStep);
        Assert.Null(session.GetResult(slide));
        session.Advance(session.FinishTime);
        var hit = session.GetResult(slide)!;
        Assert.Equal(AchievementGrade.Perfect, hit.Grade);
        Assert.InRange(Math.Abs(hit.DifferenceSeconds!.Value), 0, 2 * PlaybackSession.LogicStep);
        Assert.InRange(hit.Time, tail.Start, tail.End);
        Assert.InRange(replay.PoseAt(tail.Hand, tail.End)!.Position.DistanceTo(slide.SlidePath!.PointAt(1)), 0, 1e-7);
    }

    [Fact]
    public void ReleasedHandCanPlayPairedStrikesWhileTheSlowCircleIsWaiting()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}1>1[1:2],,,,7/3,6/4,,,E", first: 1));
        Assert.True(plan.IsSolved);
        var prefix = Assert.Single(plan.Strokes, s => s.Method == "slide-prepare");
        var tail = Assert.Single(plan.Strokes, s => s.Method == "slide-resume");
        var hits = plan.Strokes.Where(s => s.Start > prefix.End && s.End < tail.Start).ToArray();
        Assert.Equal(4, hits.Length);
        Assert.Equal(2, hits.Count(s => s.Hand == prefix.Hand));
        Assert.All(hits, s => Assert.Equal(InputChannel.Button, s.Channel));
    }

    [Fact]
    public void NormalCircleIsOneUninterruptedStroke()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}1>1[4:3],E", first: 1));
        Assert.True(plan.IsSolved);
        var s = Assert.Single(plan.Strokes, a => a.Technique == HandTechnique.Slide);
        Assert.All(plan.Replay.TrackFor(s.Hand)!.Frames.Where(f => f.Time >= s.Start && f.Time < s.End),
            f => Assert.NotEmpty(f.Contacts));
    }

    [Theory]
    [InlineData("1>4[1:2],,,,,,,,4-7[4:2]")]
    [InlineData("1>4[0.5##4],8<5[0.5##4]")]
    [InlineData("1>4[0.5##4]/8<5[0.5##3.5]")]
    public void ConnectedPathsAndIndependentTailRhythmsStayIntact(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{4}}{source},E", first: 1.001));
        Assert.True(plan.IsSolved);
        foreach (var slide in plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide))
        {
            var stroke = Assert.Single(plan.Strokes, s => s.NoteId == slide.Id);
            Assert.True(stroke.Start < slide.SlideStartTime + .15);
            Assert.True(stroke.End - stroke.Start > .5 * slide.Duration);
        }
    }

    [Theory]
    [InlineData("1>4[1:2]/8<5[1:2]")]
    [InlineData("1>4[0.5##4],8<5[0.5##3.5]")]
    public void CommonTailAndQuietMiddleAllowTwoHandsToPrepareTogether(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{4}}{source},E", first: 1.001));
        Assert.True(plan.IsSolved);
        var prefixes = plan.Strokes.Where(s => s.Method == "slide-prepare").ToArray();
        Assert.Equal(2, prefixes.Length);
        Assert.NotEqual(prefixes[0].Hand, prefixes[1].Hand);
        Assert.Equal(prefixes[0].Start, prefixes[1].Start);
        Assert.All(prefixes, s =>
        {
            var tail = Assert.Single(plan.Strokes, t => t.NoteId == s.NoteId && t.Method == "slide-resume");
            Assert.True(tail.Start > s.End + 1);
            Assert.Equal(s.Hand, tail.Hand);
        });
    }

    [Fact]
    public void EarlyTouchOnTheTailSensorHasToLiftBeforeClearingTheCircle()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}5<4[1:3],,,E4,,,2,,7,E", first: 1.001));
        Assert.True(plan.IsSolved);
        var start = Assert.Single(plan.Strokes, s => s.Method == "slide-prepare");
        var end = Assert.Single(plan.Strokes, s => s.Method == "slide-resume");
        var touch = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        Assert.True(start.Start > touch.End);
        Assert.Equal(HandSide.Left, start.Hand);
        Assert.Equal(HandSide.Right, end.Hand);
        Assert.True(plan.Results.Single(r => r.Note.Id == start.NoteId).Time >= end.Start);
    }

    [Theory]
    [InlineData("2q3[0.5##4.73]/7p6[0.5##4.73]")]
    [InlineData("3p2[0.5##4.73]/6q7[0.5##4.73]")]
    public void MirroredLoopsKeepTheirHandClearanceWhileClearingBothQueuesEarly(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{1}}{source},E", first: 1.003));
        Assert.True(plan.IsSolved);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var slides = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var start = slides[0].SlideStartTime;
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(start + 1);
        foreach (var note in slides)
        {
            var parts = plan.Strokes.Where(s => s.NoteId == note.Id).ToArray();
            Assert.Equal(2, parts.Length);
            Assert.Equal(start, parts[0].Start, 6);
            Assert.InRange(parts[0].End - start, .25, 1);
            Assert.True(parts[1].Start >= start + 4);
            Assert.InRange(session.SlideTrace.Last(t => t.NoteId == note.Id).RemainingAreas, 1, 2);
            Assert.Null(session.GetResult(note));
            Assert.Empty(plan.Replay.PoseAt(parts[0].Hand, start + 1)!.Contacts);
            Assert.InRange(Math.Abs(plan.Results.Single(e => e.Note.Id == note.Id).DifferenceSeconds!.Value),
                0, 2 * PlaybackSession.LogicStep);
        }
    }

    [Theory]
    [InlineData("3V57[0.5##1]V16[#5.5],,3V14[0.5##3.8]")]
    [InlineData("6V42[0.5##1]V83[#5.5],,6V85[0.5##3.8]")]
    public void StaggeredTurnsWaitAtTheirOwnTails(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{4}}{source},E", first: 1.003));
        Assert.True(plan.IsSolved);
        var slides = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(slides[1].SlideStartTime + 1);
        foreach (var slide in slides)
        {
            var progress = session.SlideTrace.Last(t => t.NoteId == slide.Id);
            Assert.Equal(slide.SlidePath!.Segments.Count - 1, progress.Segment);
            Assert.InRange(progress.RemainingAreas, 1, 2);
            Assert.Null(session.GetResult(slide));
        }
        session.Advance(session.FinishTime);
        Assert.True(session.GetResult(slides[0])!.Time - session.GetResult(slides[1])!.Time > 1);
    }

    [Theory]
    [InlineData("5-1")]
    [InlineData("4-8")]
    public void LaterFastSlideCanFinishAnAlreadyPreparedSlowSlide(string shape)
    {
        var chart = SimaiParser.ParseChart($"(120){{4}}{shape}[0.5##9],,,,,,,,,,,,,,,{shape}[0.5##0.15],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var prep = Assert.Single(plan.Strokes, s => s.NoteId == slides[0].Id);
        var quick = Assert.Single(plan.Strokes, s => s.NoteId == slides[1].Id);
        Assert.True(prep.End < slides[0].SlideStartTime + .5);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(quick.Start - PlaybackSession.LogicStep);
        Assert.InRange(session.SlideTrace.Last(t => t.NoteId == slides[0].Id).RemainingAreas, 1, 2);
        Assert.Null(session.GetResult(slides[0]));
        session.Advance(session.FinishTime);
        Assert.All(slides, n => Assert.InRange(session.GetResult(n)!.Time, quick.Start, quick.End + PlaybackSession.LogicStep));
    }

    [Fact]
    public void ShortSlideClearsItsPrefixImmediatelyAndFreesBothHandsUntilTheTail()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}1-5[1:2],,7,3,7,3,,7,,E", first: 1.001));
        Assert.True(plan.IsSolved);
        var slide = Assert.Single(plan.Chart.Notes, n => n.Kind == NoteKind.Slide);
        var prefix = Assert.Single(plan.Strokes, s => s.Method == "slide-prepare");
        var tail = Assert.Single(plan.Strokes, s => s.Method == "slide-resume");
        Assert.Equal(slide.SlideStartTime, prefix.Start, 6);
        Assert.True(prefix.End < 2);
        var hits = plan.Strokes.Where(s => s.Start > prefix.End && s.End < tail.Start).ToArray();
        Assert.Equal(5, hits.Length);
        Assert.Equal(2, hits.Select(s => s.Hand).Distinct().Count());
        Assert.InRange(plan.Results.Single(r => r.Note.Id == slide.Id).Time, tail.Start, tail.End);
        Assert.Equal(0, plan.Replay.PoseAt(tail.Hand, tail.End)!.Position.DistanceTo(slide.SlidePath!.PointAt(1)), 6);
    }
}
