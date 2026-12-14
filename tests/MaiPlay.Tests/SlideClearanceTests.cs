using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class SlideClearanceTests
{
    [Theory]
    [InlineData("3qq5[1:2]/7qq1[1:2]")]
    [InlineData("7pp4[1:2]/3pp8[1:2]")]
    [InlineData("6qq3[0.3##3.92]/2qq7[0.303##3.917]")]
    public void IntersectingLoopsShareTheMiddleAndReleaseBeforeBothTails(string source)
    {
        var plan = Solve(source);
        var mid = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide).Max(n => n.SlideStartTime + n.Duration / 2);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(mid);
        foreach (var slide in plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide))
        {
            var strokes = plan.Strokes.Where(s => s.NoteId == slide.Id).ToArray();
            var prepare = Assert.Single(strokes, s => s.Method == "slide-prepare");
            var tail = Assert.Single(strokes, s => s.Method == "slide-resume");
            Assert.NotEqual(strokes[0].Hand, tail.Hand);
            Assert.True(prepare.End < mid && tail.Start > mid);
            Assert.Empty(plan.Replay.PoseAt(tail.Hand, mid)!.Contacts);
            Assert.InRange(session.SlideTrace.Last(t => t.NoteId == slide.Id).RemainingAreas, 1, 2);
            var end = plan.Replay.PoseAt(tail.Hand, tail.End)!;
            Assert.InRange(end.Position.DistanceTo(slide.SlidePath!.PointAt(1)), 0, 1e-6);
        }
    }

    [Theory]
    [InlineData("7s3[0.3##0.6625],1-5[0.3##0.3]-1[#0.3]")]
    [InlineData("2z6[0.3##0.6625],8-4[0.3##0.3]-8[#0.3]")]
    [InlineData("3qq5[1:1]/7qq1[1:1]")]
    public void ShortOrChainedSlidesExchangeWithoutLifting(string source)
    {
        var plan = Solve(source);
        foreach (var hand in plan.Tracks)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == hand.Hand && s.Technique == HandTechnique.Slide).ToArray();
            Assert.Equal(2, strokes.Length);
            Assert.NotEqual(strokes[0].NoteId, strokes[1].NoteId);
            Assert.Equal(strokes[0].End, strokes[1].Start);
            Assert.All(hand.Frames.Where(f => f.Time >= strokes[0].Start && f.Time < strokes[1].End),
                f => Assert.NotEmpty(f.Contacts));
        }
    }

    [Theory]
    [InlineData("8<5[4:1]-1[4:1]", HandSide.Left)]
    [InlineData("1>4[4:1]-8[4:1]", HandSide.Right)]
    public void ThroughSlideGoesAroundTheStationaryHold(string source, HandSide hand)
    {
        var plan = Solve("Ch[1:3],,,,,,,,,,,," + source);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        var hold = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        Assert.Equal(hand, slide.Hand);
        Assert.NotEqual(slide.Hand, hold.Hand);
        var center = plan.Replay.PoseAt(hold.Hand, hold.Start)!.Position;
        var closest = plan.Replay.TrackFor(hand)!.Frames.Where(f => f.Time >= slide.Start && f.Time < slide.End)
            .MinBy(f => f.Position.DistanceTo(center))!;
        Assert.Equal(center, plan.Replay.PoseAt(hold.Hand, closest.Time)!.Position);
        Assert.True(hand == HandSide.Left ? closest.Position.X < center.X : closest.Position.X > center.X);
    }

    private static HandPlan Solve(string source)
    {
        var chart = SimaiParser.ParseChart($"(120){{32}}{source},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var motion = new PlayerMotion(plan.Replay);
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        for (var time = slides.Min(n => n.SlideStartTime); time < slides.Max(n => n.EndTime); time += PlaybackSession.LogicStep)
            Assert.False(PlayerMotion.Overlap(motion.At(time)));
        return plan;
    }
}
