using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class TouchArcTests
{
    [Fact]
    public void CrossRingLinesAlternateFromTheirEntrySides()
    {
        var chart = SimaiParser.ParseChart("(178){24}D8/A7,E7,B6,B5,E5,A4,A3/D4,E3,B2,B1,E1,A8," +
            "A6/D6,E7,B7,B8,E1,A1,A2/D2,E3,B3,B4,E5,A5,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.Equal(24, plan.Strokes.Count);
        var replay = new HandReplay(plan.Tracks);
        for (var i = 0; i < plan.Strokes.Count; i++)
        {
            var s = plan.Strokes[i];
            Assert.Equal(i / 6 % 2 == 0 ? HandSide.Left : HandSide.Right, s.Hand);
            Assert.Equal(i % 6 == 0 ? null : plan.Strokes[i - 1].NoteId, s.SweepFromNoteId);
            Assert.Equal(4, replay.PoseAt(s.Hand, s.Start)!.Contacts.Count);
        }
        var probe = new DemandCoverageProbe(chart);
        Assert.All(chart.Notes, n => Assert.True(probe.IsCoveredByInputs(n, replay.Events), n.TouchArea));
    }

    [Theory]
    [InlineData("D6,A6,D7,A7,D8,A8,D1,A1,D2,A2,D3,A3,D4,A4,D5,A5,D6,A6,E7f/A7/D7", HandSide.Left)]
    [InlineData("D4,A3,D3,A2,D2,A1,D1,A8,D8,A7,D7,A6,D6,A5,D5,A4,D4,A3,E3f/A2/D3", HandSide.Right)]
    public void OuterRingRunsThroughTheFinalChordOnOnePalm(string source, HandSide hand)
    {
        var chart = SimaiParser.ParseChart($"(198){{32}}{source},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.All(plan.Strokes, s => Assert.Equal(hand, s.Hand));
        Assert.Equal(19, plan.Strokes.Count);
        foreach (var (a, b) in plan.Strokes.Zip(plan.Strokes.Skip(1)))
        {
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            Assert.Equal(a.End, b.Start);
        }
        var replay = new HandReplay(plan.Tracks);
        for (var time = plan.Strokes[0].Start; time < plan.Strokes[^1].End; time += PlaybackSession.LogicStep)
        {
            var palm = replay.PoseAt(hand, time)!;
            Assert.Single(palm.Contacts);
            Assert.InRange(palm.Position.DistanceTo(default), .65, .9);
        }
        var check = new DemandCoverageProbe(chart);
        Assert.All(chart.Notes.TakeLast(3), n => Assert.True(check.IsCoveredByInputs(n, replay.Events), n.TouchArea));
        Assert.Equal(2, plan.Diagnostics!.CoveredDemands.Count);
        Assert.All(plan.Diagnostics.CoveredDemands, d => Assert.Equal(plan.Strokes[^1].NoteId, Assert.Single(d.ActionDemandIds)));
    }

    [Theory]
    [InlineData("B2/B6,B3/B7,B4/B8")]
    [InlineData("B7/B3,B6/B2,B5/B1")]
    public void CenterHoldRollsAlongItsOwnLaneWithoutLettingGo(string lanes)
    {
        var chart = SimaiParser.ParseChart($"(180){{4}}Ch[#4]/B2/B6,,,,,,{{16}}{lanes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        var anchor = new HandReplay([plan.Replay.TrackFor(hold.Hand)!]);
        var center = anchor.Events.Where(e => e.Area == "C" && e.Time >= hold.Start).ToArray();
        Assert.Equal(2, center.Length);
        Assert.True(center[0].IsDown && !center[1].IsDown);
        Assert.Equal(center[0].Source, center[1].Source);
        Assert.Equal(hold.Start, center[0].Time, 6);
        Assert.Equal(hold.End, center[1].Time, 6);
        var check = new DemandCoverageProbe(chart);
        var targets = chart.Notes.Where(n => n.Time > hold.Start && n.Kind == NoteKind.Touch).ToArray();
        foreach (var n in targets)
        {
            if ((hold.Hand == HandSide.Right) == (n.StartPosition <= 4))
            {
                Assert.True(check.IsCoveredByInputs(n, anchor.Events), n.TouchArea);
                Assert.Contains(plan.Diagnostics!.CoveredDemands, c => c.DemandId == n.Id &&
                    c.ActionDemandIds.SequenceEqual([hold.NoteId]));
            }
            else Assert.NotEqual(hold.Hand, Assert.Single(plan.Strokes, s => s.NoteId == n.Id).Hand);
        }
        var free = plan.Strokes.Where(s => s.Start > hold.Start && s.Hand != hold.Hand).ToArray();
        Assert.Equal(3, free.Length);
        Assert.All(free.Skip(1), s => Assert.NotNull(s.SweepFromNoteId));
    }

    [Fact]
    public void AReverseAndAPauseNeedSeparateGestures()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(180){16}A2,D3,A3,D3,A2,,,,A1,D2,A2,E", first: 1));
        Assert.True(plan.IsSolved);
        Assert.DoesNotContain(plan.Strokes, s => s.NoteId == 3 && s.SweepFromNoteId == 2 ||
            s.NoteId == 5 && s.SweepFromNoteId == 4);
    }
}
