using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SlideFinishTests
{
    [Theory]
    [InlineData("1>4[4:1]", 1)]
    [InlineData("8<5[0.5##0.32]", 1.002)]
    [InlineData("1>4[4:1]/8<5[4:1]", 1.003)]
    public void OrdinaryArcsLeadTheStarThroughTheMiddleAndFinishSlightlyEarly(string source, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{4}}{source},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        foreach (var note in chart.Notes.Where(n => n.Kind == NoteKind.Slide))
        {
            var stroke = Assert.Single(plan.Strokes, s => s.NoteId == note.Id);
            Assert.Equal(note.SlideStartTime, stroke.Start, 6);
            var midpoint = note.SlidePath!.PointAt(.5);
            var closest = plan.Replay.TrackFor(stroke.Hand)!.Frames.Where(f => f.Time >= stroke.Start && f.Time < stroke.End)
                .MinBy(f => f.Position.DistanceTo(midpoint))!;
            Assert.True(closest.Time < stroke.Start + note.Duration / 2 - PlaybackSession.LogicStep);
            var hit = plan.Results.Single(e => e.Note.Id == note.Id);
            Assert.InRange(hit.DifferenceSeconds!.Value, -.03, -.005);
            Assert.InRange(stroke.End, hit.Time, note.EndTime);
        }
    }

    [Fact]
    public void AcceleratingStaggeredArcsMustNotLoseTheSharedTailHit()
    {
        var chart = SimaiParser.ParseChart("(190){4}3p7[8:1]/4q8[8:1],3/4,{8}2b,1,3,8,4,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var tails = plan.Results.Where(e => e.Note.Kind == NoteKind.Slide).ToArray();
        Assert.Equal(2, tails.Length);
        Assert.Equal(tails[0].Time, tails[1].Time);
        Assert.All(tails, hit => Assert.True(hit.DifferenceSeconds < .06));
    }

    [Fact]
    public void RestrikeStillHasTimeToTransferFromTheButtonBeforeAccelerating()
    {
        var chart = SimaiParser.ParseChart("(120){4}1-5[0.5##0.15],1,E", first: 1.002);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        var strike = plan.Strokes.Last(s => s.Hand == slide.Hand && s.Channel == InputChannel.Button);
        var travel = new HumanMotionModel().ButtonTransferTime(plan.Replay.PoseAt(strike.Hand, strike.End)!.Position,
            plan.Replay.PoseAt(slide.Hand, slide.Start)!.Position);
        Assert.True(slide.Start >= strike.End + travel - 1e-8);
        Assert.InRange(slide.End - slide.Start, .13, .145);
    }

    [Theory]
    [InlineData("1,2,3,4,,,1,2,3,4,,,1,2,3,4", 1)]
    [InlineData("8,7,6,5,,,8,7,6,5,,,8,7,6,5", -1)]
    [InlineData("5,6,7,8,1,2,3,4", 1)]
    [InlineData("4,3,2,1,8,7,6,5", -1)]
    public void ScreenSweepCarriesThroughTheLastSectorAndLiftsWithMomentum(string keys, int direction)
    {
        var chart = SimaiParser.ParseChart($"(199){{32}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var strokes = plan.Strokes.OrderBy(s => s.Start).ToArray();
        var hand = Assert.Single(strokes.Select(s => s.Hand).Distinct());
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        var tails = strokes.Where(s => !strokes.Any(next => next.SweepFromNoteId == s.NoteId)).ToArray();
        Assert.Equal(keys.Contains(",,,") ? 3 : 1, tails.Length);
        foreach (var tail in tails)
        {
            Assert.Equal(InputChannel.Touch, tail.Channel);
            var first = HandReplay.FrameIndexAt(frames, tail.Start);
            var last = HandReplay.FrameIndexAt(frames, tail.End);
            var center = ContactTrajectoryCompiler.TouchCentre($"A{chart.Notes[tail.NoteId].StartPosition}");
            double Angle(ChartPoint p) => Math.Atan2(p.Y, p.X);
            double Progress(int i) => direction * Math.IEEERemainder(Angle(frames[i].Position) - Angle(center), 2 * Math.PI);
            double Speed(int i) => (Progress(i) - Progress(i - 1)) / (frames[i].Time - frames[i - 1].Time);
            Assert.True(Progress(first) < 0);
            Assert.InRange(Progress(last), .001, Math.PI / 8);
            Assert.InRange(Speed(first + 1) / Speed(first), .95, 1.01);
            for (var i = first + 1; i <= last; i++)
            {
                Assert.True(Speed(i) > 0 && Speed(i) < Speed(i - 1));
                Assert.True(Math.Abs(frames[i].Position.DistanceTo(default) - center.DistanceTo(default)) <=
                    Math.Abs(frames[i - 1].Position.DistanceTo(default) - center.DistanceTo(default)) + 1e-8);
            }
            Assert.InRange(frames[last - 1].Position.DistanceTo(center), 0, 1e-8);
            Assert.NotEmpty(frames[last - 1].Contacts);
            Assert.Empty(frames[last].Contacts);
            if (tail != tails[^1])
            {
                Assert.Empty(frames[last + 1].Contacts);
                Assert.True(Progress(last + 1) > Progress(last));
            }
        }
    }

    [Theory]
    [InlineData("7/3<6[8:1],7/3h[4:1],,,7/4", HandSide.Left)]
    [InlineData("2/6>3[8:1],2/6h[4:1],,,2/5", HandSide.Right)]
    public void AFreeHandCanPickUpTheSlideInsideTheHeldButton(string notes, HandSide moving)
    {
        var chart = SimaiParser.ParseChart($"(145){{8}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var note = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        var path = Assert.Single(plan.Strokes, s => s.NoteId == note.Id);
        Assert.Equal(moving, path.Hand);
        Assert.NotEqual(hold.Hand, path.Hand);
        Assert.Equal(note.SlideStartTime, path.Start, 6);
        Assert.Equal(chart.Notes[hold.NoteId].EndTime, hold.End, 6);
        var point = plan.Replay.PoseAt(path.Hand, path.Start)!.Position;
        Assert.True(point.DistanceTo(default) < 1);
        Assert.Equal(0, plan.Replay.PoseAt(path.Hand, path.End)!.Position.DistanceTo(note.SlidePath!.PointAt(1)), 6);
    }

    [Theory]
    [InlineData("1-5[4:1]")]
    [InlineData("7>2[4:2]")]
    [InlineData("4p8[4:2]")]
    [InlineData("8-4[4:2]")]
    public void CleanSlideContinuesAlongPathAfterFirstPerfect(string source)
    {
        var chart = SimaiParser.ParseChart($"(150){{1}}{source},E", first: 1);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var stroke = plan.Strokes.Single(s => s.NoteId == slide.Id);
        var frames = plan.Tracks.Single(t => t.Hand == stroke.Hand).Frames;
        var release = frames.Single(f => f.Time == stroke.End);
        var judged = plan.Results.Single(r => r.Note.Id == slide.Id);
        Assert.True(release.Time > judged.Time);
        Assert.Empty(release.Contacts);
        Assert.InRange(release.Position.DistanceTo(slide.SlidePath!.PointAt(1)), 0, 1e-7);
        var last = frames.Last(f => f.Time < release.Time);
        Assert.NotEmpty(last.Contacts);
        Assert.InRange(last.Position.DistanceTo(slide.SlidePath.PointAt(
            (last.Time - stroke.Start) / (stroke.End - stroke.Start))), 0, 1e-7);
    }

    [Theory]
    [InlineData("3>7[4:2]*>5[4:3]*>3[4:4]/7<3[4:2]*<1[4:3]*<7[4:4]")]
    [InlineData("1>5[4:2]*>7[4:3]*>1[4:4]")]
    public void SharedPrefixFollowsTheLongestArc(string source)
    {
        var chart = SimaiParser.ParseChart($"(60){{1}}{source},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var arcs = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        var paths = source.Contains('/') ? 2 : 1;
        Assert.Equal(paths, arcs.Select(s => s.Hand).Distinct().Count());
        Assert.Equal(paths, arcs.Select(s => s.NoteId).Distinct().Count());
        Assert.All(arcs, s => Assert.Equal("shared-path", s.Method));
        Assert.Equal(2 * paths, plan.Diagnostics!.CoveredDemands.Count);
        if (paths == 2)
        {
            Assert.Equal(4, arcs.Length);
            Assert.All(arcs.GroupBy(s => s.NoteId), g => Assert.NotEqual(g.First().Hand, g.Last().Hand));
        }
    }

    [Theory]
    [InlineData("1h[#0.5]/8,,,,2,3,4,5,6")]
    [InlineData("8h[#0.5]/1,,,,7,6,5,4,3")]
    public void SweepCanEnterBesideAHeldButton(string source)
    {
        var chart = SimaiParser.ParseChart($"(180){{32}}{source},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hold = chart.Notes.Single(n => n.Kind == NoteKind.Hold);
        var anchor = plan.Strokes.Single(s => s.NoteId == hold.Id);
        var arc = plan.Strokes.Where(s => s.Start > hold.Time + .025).ToArray();
        Assert.Equal(5, arc.Length);
        Assert.All(arc, s => Assert.NotEqual(anchor.Hand, s.Hand));
        Assert.All(arc.Skip(1), s => Assert.NotNull(s.SweepFromNoteId));
    }
}
