using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class StrikeRecoveryTests
{
    [Theory]
    [InlineData("(178){32}1/7,2/6,3/5,4,,,,2,,1,,2,,1,,2,,3,E")]
    [InlineData("(176){32}2/8,3/7,4/6,5,,,,7,,7,E")]
    public void ConvergingSweepsKeepTheLastKeyBeforeTheNextPhrase(string source)
    {
        var plan = Solve(source);
        var last = Assert.Single(plan.Strokes, s => s.NoteId == 6);
        var from = Assert.Single(plan.Strokes, s => s.NoteId == last.SweepFromNoteId);
        Assert.InRange(from.NoteId, 4, 5);
        Assert.Equal(from.Hand, last.Hand);
    }

    [Fact]
    public void StaggeredTouchHoldsCanSpreadAcrossEachPalmWithoutDroppingTheAnchors()
    {
        var plan = Solve("(100){4}E3h[#2.4],E4h[#1.8],E6h[#1.2],E7h[#0.6],C/B4/B5,E");
        var holds = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.TouchHold)
            .OrderBy(s => s.Start).ToArray();
        Assert.Equal(4, holds.Length);
        Assert.Equal(holds[0].Hand, holds[1].Hand);
        Assert.Equal(holds[2].Hand, holds[3].Hand);
        Assert.NotEqual(holds[0].Hand, holds[2].Hand);
        Assert.All(holds, s => Assert.True(s.End > holds[^1].Start));
    }

    [Fact]
    public void NarrowingTheHeldPalmRestoresTheOtherHandsClick()
    {
        var chart = SimaiParser.ParseChart("(120){4}B8h[#1]/E8h[#1]/A8h[#1],B1,E", first: 1);
        var p = ChartPoint.Lerp(TouchCentre("B8"), TouchCentre("E8"), .5);
        var q = TouchCentre("B1");
        HandTrack[] tracks =
        [
            new(HandSide.Left, ContactFrames([new(1, p, new(1, 0)), new(2, p)], InputChannel.Touch, 0)),
            new(HandSide.Right, ContactFrames([new(1.5, q), new(1.5 + Pulse, q)], InputChannel.Touch, 0))
        ];
        var replay = new HandReplay(tracks);
        var (results, achievement, dx) = PlanVerification.Replay(chart, replay, default);
        var model = new HumanMotionModel();
        var plan = new HandPlan(chart, tracks, replay,
            [new(0, HandSide.Left, 1, 2, InputChannel.Touch), new(3, HandSide.Right, 1.5, 1.5 + Pulse, InputChannel.Touch)],
            results, achievement, dx, []) { Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>()) };
        Assert.Equal("B1", Assert.Single(plan.Errors).Note.TouchArea);

        var after = StrikeRecovery.Improve(plan, model, default);
        Assert.True(after.IsSolved);
        Assert.Same(tracks[1], after.Replay.TrackFor(HandSide.Right));
        Assert.Single(after.Replay.PoseAt(HandSide.Left, 1.5)!.Contacts);
    }

    [Fact]
    public void TwoFastTouchLinesFollowTheirOwnHandIntoTheHeldScreenArea()
    {
        var plan = Solve("(125){#0.62}4h[#0.6]/5h[#1.32],{#0.02}E4,B3,B2,E2," +
            "{#0.64}1xh[#1.32],{#0.02}E6,B6,B7,E8,8xh[#0.6],E");
        var first = plan.Strokes.Where(s => s.NoteId is >= 2 and <= 6).ToArray();
        var second = plan.Strokes.Where(s => s.NoteId >= 7).ToArray();
        Assert.NotEqual(Assert.Single(first.Select(s => s.Hand).Distinct()),
            Assert.Single(second.Select(s => s.Hand).Distinct()));
        Assert.All(first.Concat(second), s => Assert.Equal(InputChannel.Touch, s.Channel));
    }

    [Fact]
    public void PassingAnExButtonOnASlideStillAllowsTwoDistinctStrikes()
    {
        const string path = "[0.238095238095##0.119047619048]";
        var plan = Solve($"(126){{16}}8x,8-3{path},4,8x,,2x,2-5{path},4,2x,,8x<6{path},E");
        var strikes = plan.Results.Where(e => e.Note.Id is 5 or 6).ToArray();
        Assert.Equal(2, strikes.Length);
        Assert.All(strikes, e => Assert.InRange(Math.Abs(e.DifferenceSeconds!.Value), 0, HeadJudgements.TapCriticalWindow));
    }

    [Fact]
    public void SlideTailCanTimeItsScreenContactToTheNextHeadWithoutAnExtraButtonStrike()
    {
        const string path = "[0.285714285714##1.142857142857]";
        var plan = Solve($"(210){{#1.142857142857}}1>5{path},5s1{path},1<5{path},5z1{path},{{#0.285714285714}}8,7,E");
        var slide = Assert.Single(plan.Strokes, s => s.NoteId == 3);
        var covered = Assert.Single(plan.Diagnostics!.CoveredDemands, c => c.DemandId == 4);
        Assert.Equal(slide.NoteId, Assert.Single(covered.ActionDemandIds));
        Assert.DoesNotContain(plan.Strokes, s => s.NoteId == covered.DemandId);
        var end = plan.Replay.PoseAt(slide.Hand, slide.End)!.Position;
        Assert.True(end.DistanceTo(plan.Chart.Notes[slide.NoteId].SlidePath!.PointAt(1)) < 1e-8);
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics.TechniqueUsage.Values.Sum());
    }

    [Theory]
    [InlineData("A1/D2,A2/D3,A3/D4,A4/D5,A5/D6,A6/D7,A7/D8,A8/D1", "1x,2x,3x,4x,5x,6x,2,3,4,5,6,7")]
    [InlineData("A8/D8,A7/D7,A6/D6,A5/D5,A4/D4,A3/D3,A2/D2,A1/D1", "8x,7x,6x,5x,4x,3x,7,6,5,4,3,2")]
    public void AlternatingSensorPairsAndTheirExitUseAContinuousScreenSweep(string lap, string taps)
    {
        var plan = Solve($"(178){{32}}{lap},{lap},{{24}}{taps},E");
        var ring = plan.Strokes.Where(s => s.NoteId <= 33).ToArray();
        Assert.Single(ring.Select(s => s.Hand).Distinct());
        Assert.Equal(34, ring.Length);
        Assert.All(ring, s => Assert.Equal(InputChannel.Touch, s.Channel));
        foreach (var (from, to) in ring.Zip(ring.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
    }

    private static HandPlan Solve(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1));
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Id} {e.Grade}")));
        var replay = PlanVerification.Replay(plan.Chart, new HandReplay(plan.Tracks), default);
        Assert.Equal(plan.Chart.Notes.Count, replay.Results.Length);
        Assert.All(replay.Results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        return plan;
    }
}
