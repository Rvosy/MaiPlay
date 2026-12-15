using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepHandoffTests
{
    [Theory]
    [InlineData(180, 1, "2,3,4,5/8b,7,6,5,1b/4,8,7,6,5/8b,7,6,5,1b/4,8,7,6,8b,1,8,1", HandSide.Left)]
    [InlineData(170, 1.003, "7,6,5,4/1b,2,3,4,8b/5,1,2,3,4/1b,2,3,4,8b/5,1,2,3,1b,8,1,8", HandSide.Right)]
    [InlineData(195, 1.002, "2,3,4,8b/5,7,6,5,4/1b,8,7,6,8b/5,7,6,5,4/1b,8,7,6,8b,1,8,1", HandSide.Left)]
    public void ChordStartsTheNextSweepOnTheWaitingHand(int bpm, double first, string notes, HandSide hand)
    {
        var chart = SimaiParser.ParseChart($"({bpm}){{16}}{notes},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var strokes = plan.Strokes.OrderBy(s => chart.Notes[s.NoteId].Time).ToArray();
        var other = hand == HandSide.Left ? HandSide.Right : HandSide.Left;
        Sweep(plan, strokes[3..10].Where(s => s.Hand == hand).ToArray(), hand);
        Sweep(plan, strokes[8..15].Where(s => s.Hand == other).ToArray(), other);
        Sweep(plan, strokes[13..20].Where(s => s.Hand == hand).ToArray(), hand);
        Sweep(plan, strokes[18..23].Where(s => s.Hand == other).ToArray(), other);
        Assert.Equal(new[] { hand, other, hand, other }, strokes[^4..].Select(s => s.Hand));
    }

    [Fact]
    public void RestAfterTheChordKeepsTheNextSweepSeparate()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(180){16}2,3,4,5/8b,,,7,6,5,1b/4,E", first: 1.003));
        PlanAssert.Solved(plan);
        Assert.Null(plan.Strokes.Single(s => plan.Chart.Notes[s.NoteId].StartPosition == 7).SweepFromNoteId);
    }

    [Theory]
    [InlineData(264, 1.003, "1$<5[4:1],8$<4[4:1],7$<3[4:1],6$>2[4:1]", HandSide.Right, false)]
    [InlineData(250, 1.001, "2/6,,,,8$>4[4:1],1$>5[4:1],2$>6[4:1],3$<7[4:1],8,,,,1", HandSide.Left, true)]
    [InlineData(230, 1.002, "3/7,,,,4$<8[4:1],5$<1[4:1],6$<2[4:1],7$>3[4:1],4,,,,5", HandSide.Right, true)]
    public void StaggeredArcHeadsContinueIntoTheSlidesWithoutLifting(int bpm, double start, string keys,
        HandSide hand, bool repeat)
    {
        var chart = SimaiParser.ParseChart($"({bpm}){{16}}{keys},E", first: start);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var heads = plan.Strokes.Where(s => chart.Notes[s.NoteId].IsStar && s.Technique == HandTechnique.Rotation).ToArray();
        Assert.Equal(4, heads.Length);
        Assert.All(heads, s => Assert.Equal(hand, s.Hand));
        var arc = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        Assert.Equal(hand, arc.Hand);
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        var first = HandReplay.FrameIndexAt(frames, heads[0].Start);
        var last = HandReplay.FrameIndexAt(frames, arc.End);
        Assert.All(frames.Skip(first).Take(last - first), f =>
            Assert.Contains(f.Contacts, c => c.Channel == InputChannel.Touch));
        Assert.Empty(frames[last].Contacts);
        Assert.Equal(3, plan.Diagnostics!.CoveredDemands.Count(c => c.ActionDemandIds.Contains(arc.NoteId)));
        if (repeat)
        {
            var tap = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Strike &&
                chart.Notes[s.NoteId].StartPosition == chart.Notes[arc.NoteId].StartPosition);
            Assert.NotEqual(hand, tap.Hand);
            Assert.InRange(tap.Start, arc.Start, arc.End);
        }
    }

    [Theory]
    [InlineData("1$<5[4:1],8$<4[4:1],7$>3[4:1]")]
    [InlineData("1$<5[4:1],8$<4[4:1],,,7$<3[4:1]")]
    public void ReversalOrRestBreaksTheSharedArc(string keys)
    {
        var chart = SimaiParser.ParseChart($"(240){{16}}{keys},E", first: 1.002);
        Assert.DoesNotContain(HumanPlanner.Plan(chart).Strokes, s => s.Method == "star-sweep");
    }

    [Theory]
    [InlineData("2,3,4,7,6,5,3,4,5,6,5,4,2,3,4,7,6,5", "0.083333", 1.003, HandSide.Right)]
    [InlineData("6,5,4,3,4,5", "0.08", 1.001, HandSide.Left)]
    [InlineData("2,1,8,7,8,1", "0.075", 1.002, HandSide.Right)]
    public void MirroredTriplesKeepTheirGroupsAcrossTheCentre(string keys, string step, double start, HandSide first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}{keys},E", first: start);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hand = first;
        foreach (var group in plan.Strokes.Chunk(3))
        {
            Sweep(plan, group, hand);
            hand = hand == HandSide.Left ? HandSide.Right : HandSide.Left;
        }
    }

    [Theory]
    [InlineData("2,3,4,5,6,7,1$-4[0.228##0.114]/8$-5[0.228##0.114]", "0.076", 1.003, HandSide.Right)]
    [InlineData("7,6,5,4,3,2,8/1", "0.08", 1.001, HandSide.Left)]
    public void CrossSideSweepRelaysBeforeTheClosingChord(string keys, string step, double start, HandSide first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}{keys},E", first: start);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var buttons = plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Tap).ToArray();
        var second = first == HandSide.Right ? HandSide.Left : HandSide.Right;
        Sweep(plan, buttons[..3], first);
        Sweep(plan, buttons.Where(s => s.Hand == second).ToArray(), second);
        var chord = buttons.Where(s => chart.Notes[s.NoteId].Time == chart.Notes[6].Time).ToArray();
        Assert.Equal(2, chord.Length);
        Assert.Null(Assert.Single(chord, s => s.Hand == first).SweepFromNoteId);
    }

    [Theory]
    [InlineData("1,2,3,4,5", "0.055", 1.003)]
    [InlineData("8,7,6,5,4", "0.025", 1.001)]
    [InlineData("3,4,5,6,7", "0.0225", 1.002)]
    [InlineData("8h[#0],1h[#0],2h[#0],3h[#0],4h[#0]", "0.0284", 1.001)]
    public void ScreenSweepReachesTheLastAreaCentreBeforeRelease(string keys, string step, double start)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}{keys},E", first: start);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var tail = plan.Strokes[^1];
        Assert.Equal(InputChannel.Touch, tail.Channel);
        var frames = plan.Replay.TrackFor(tail.Hand)!.Frames;
        var last = HandReplay.FrameIndexAt(frames, tail.End);
        var target = ContactTrajectoryCompiler.TouchCentre($"A{chart.Notes[tail.NoteId].StartPosition}");
        Assert.NotEmpty(frames[last - 1].Contacts);
        Assert.InRange(frames[last - 1].Position.DistanceTo(target), 0, 1e-8);
        Assert.Empty(frames[last].Contacts);
    }

    [Fact]
    public void PauseBetweenMirroredTriplesKeepsTheOriginalTiming()
    {
        var chart = SimaiParser.ParseChart("(120){#0.08}3,4,5,,,6,5,4,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.DoesNotContain(plan.Strokes, s => s.Method == "sweep-relay");
        Assert.All(plan.Tracks, track => Assert.Empty(plan.Replay.PoseAt(track.Hand, 1.28)?.Contacts ?? []));
    }

    [Fact]
    public void PairedButtonSweepKeepsItsOutsideFinishBeforeWifi()
    {
        var chart = SimaiParser.ParseChart("(120){#0.056}1,2/8,3/7,4/6,5,,,,8$w4[0.224##0.112],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var tail = Assert.Single(plan.Strokes, s => s.NoteId == 7);
        Assert.Equal(InputChannel.Button, tail.Channel);
        Assert.Equal(SlidePath.ButtonPosition(5, CabinetGeometry.ButtonRadius), plan.Replay.PoseAt(tail.Hand, tail.Start)!.Position);
    }

    private static void Sweep(HandPlan plan, PlannedStroke[] group, HandSide hand)
    {
        Assert.True(group.Length >= 3);
        Assert.Null(group[0].SweepFromNoteId);
        Assert.All(group, s => Assert.Equal(hand, s.Hand));
        foreach (var (a, b) in group.Zip(group.Skip(1)))
        {
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            Assert.Contains(plan.Replay.PoseAt(hand, (a.Start + b.Start) / 2)!.Contacts, c => c.Channel == InputChannel.Button);
        }
    }
}
