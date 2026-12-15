using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SharedCircleTests
{
    [Theory]
    [InlineData("1q3[4:9]/5q7[4:9]")]
    [InlineData("8p6[4:9]/4p2[4:9]")]
    [InlineData("2q4[4:9]/6q8[4:9]")]
    [InlineData("7p5[4:9]/3p1[4:9]")]
    [InlineData("1p1[4:3]/5p5[4:3]")]
    [InlineData("1/5p3[4:8],1p7[4:7]/5")]
    public void StaggeredPalmsClearTheInnerRingBeforeBothHandsFinishOnTheirOwnSide(string notes)
    {
        var chart = SimaiParser.ParseChart($"(190){{4}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var starts = plan.Strokes.Where(s => s.Method == "slide-prepare").OrderBy(s => s.End).ToArray();
        var tails = plan.Strokes.Where(s => s.Method == "slide-resume").ToArray();
        Assert.Equal(2, starts.Length);
        Assert.Equal(2, tails.Length);
        Assert.NotEqual(starts[0].Hand, starts[1].Hand);
        var start = chart.Notes.Where(n => n.Kind == NoteKind.Slide).Max(n => n.SlideStartTime);
        Assert.InRange(starts[1].End - start, .05, .1);
        var areas = plan.Replay.Events.Where(e => e.IsDown && e.Channel == InputChannel.Touch &&
            e.Time >= start && e.Time < starts[1].End).Select(e => e.Area).ToHashSet();
        Assert.DoesNotContain(areas, area => area.StartsWith('A'));
        for (var i = 1; i <= 8; i++) Assert.Contains($"B{i}", areas);
        var middle = (starts[0].End + starts[1].End) / 2;
        Assert.Empty(plan.Replay.PoseAt(starts[0].Hand, middle)!.Contacts);
        Assert.NotEmpty(plan.Replay.PoseAt(starts[1].Hand, middle)!.Contacts);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(tails.Min(s => s.Start) - PlaybackSession.LogicStep);
        foreach (var tail in tails)
        {
            Assert.Equal(1, session.SlideTrace.Last(t => t.NoteId == tail.NoteId).RemainingAreas);
            var x = plan.Replay.PoseAt(tail.Hand, tail.End)!.Position.X;
            Assert.True(tail.Hand == HandSide.Left ? x < 0 : x > 0);
        }
    }

    [Fact]
    public void InnerPressCannotRemoveTheSlideEntryThatPlaysARepeat()
    {
        var chart = SimaiParser.ParseChart("(190){4}1/5p3[0.25##2.25],1p7[0.25##1.934210526316]/5,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var repeat = chart.Notes.Last(n => n.Kind == NoteKind.Tap && n.StartPosition == 5);
        Assert.Contains(plan.Diagnostics!.CoveredDemands, c => c.DemandId == repeat.Id);
        Assert.DoesNotContain(plan.Strokes, s => s.Method == "slide-prepare");
    }

    [Theory]
    [InlineData("1>1[4:4]/8<8[4:4]", 1)]
    [InlineData("1<1[4:3]/8>8[4:3]", 1.003)]
    [InlineData("2>2[4:3]/1<1[4:3]", 1.002)]
    [InlineData("1>8[0.3##1.275]/8<1[0.3##1.275]", 1.001)]
    [InlineData("5<4[0.5##1]/4>5[0.5##1]", 1)]
    public void OpposingRimArcsTurnBackAndLeaveTwoAreasOnEachQueue(string notes, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{4}}{notes},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var prefixes = plan.Strokes.Where(s => s.Method == "slide-prepare").ToArray();
        Assert.Equal(2, prefixes.Length);
        Assert.NotEqual(prefixes[0].Hand, prefixes[1].Hand);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(prefixes.Max(s => s.End) + 2 * PlaybackSession.LogicStep);
        foreach (var s in prefixes)
        {
            Assert.InRange(s.End - s.Start, .3, .5);
            var frames = plan.Replay.TrackFor(s.Hand)!.Frames.Where(f => f.Time >= s.Start && f.Time <= s.End).ToArray();
            var from = frames[0].Position;
            var furthest = frames.Max(f => from.DistanceTo(f.Position));
            Assert.True(furthest > 1.4 && from.DistanceTo(frames[^1].Position) < furthest - .25);
            Assert.Equal(2, session.SlideTrace.Last(t => t.NoteId == s.NoteId).RemainingAreas);
            var tail = Assert.Single(plan.Strokes, t => t.NoteId == s.NoteId && t.Method == "slide-resume");
            Assert.Equal(s.Hand, tail.Hand);
            Assert.True(tail.Start > s.End + .1);
            Assert.InRange(plan.Results.Single(r => r.Note.Id == s.NoteId).Time, tail.Start, tail.End);
        }
    }

    [Theory]
    [InlineData("1q3[4:2]/5q7[4:2],,2/6")]
    [InlineData("1>1[4:4]/8<8[4:4],,,2/6")]
    public void BothHandsCanStrikeDuringTheWait(string notes)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{4}}{notes},E", first: 1.002));
        PlanAssert.Solved(plan);
        var free = plan.Strokes.Where(s => s.Method == "slide-prepare").Max(s => s.End);
        var resume = plan.Strokes.Where(s => s.Method == "slide-resume").Min(s => s.Start);
        var hits = plan.Strokes.Where(s => s.Start > free && s.End < resume && s.Channel == InputChannel.Button).ToArray();
        Assert.Equal(2, hits.Length);
        Assert.NotEqual(hits[0].Hand, hits[1].Hand);
    }

    [Theory]
    [InlineData("1>1[4:1]/8<8[4:1]")]
    [InlineData("1>1[4:4]/8>8[4:4]")]
    [InlineData("1p5[4:2]/5p1[4:2]")]
    public void ShortOrNonOverlappingRoutesKeepTheirContinuousMotion(string notes)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{4}}{notes},E", first: 1.002));
        PlanAssert.Solved(plan);
        Assert.DoesNotContain(plan.Strokes, s => s.Method is "slide-prepare" or "slide-resume");
    }
}
