using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanDualSweepTests
{
    [Theory]
    [InlineData("2,3,4h[#0.2]/5h[#0.2]", 4)]
    [InlineData("2,3,5h[#0.2]/4h[#0.2]", 4)]
    [InlineData("7,6,4h[#0.2]/5h[#0.2]", 5)]
    [InlineData("4,5,7h[#0.3]/6h[#0.3]", 6)]
    [InlineData("2/6,3,4h[#0.25]/5h[#0.25]", 4)]
    public void SweepLandsOnTheNearestHoldAndItsPartnerPressesTheOther(string keys, int target)
    {
        var chart = SimaiParser.ParseChart($"(110){{64}}{keys},E", first: 1.003);
        var segment = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)));
        Assert.Equal(PatternKind.HoldSweep, segment.Kind);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var holds = plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Hold).ToArray();
        Assert.Equal(2, holds.Length);
        Assert.NotEqual(holds[0].Hand, holds[1].Hand);
        var landing = Assert.Single(holds, s => chart.Notes[s.NoteId].StartPosition == target);
        Assert.Equal(segment.Demands[^3].Id, landing.SweepFromNoteId);
        foreach (var stroke in holds)
        {
            var pose = plan.Replay.PoseAt(stroke.Hand, stroke.Start + .1)!;
            Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Button);
        }
    }

    [Theory]
    [InlineData("1/8,2h[#0]/7h[#0],3h[#0]/6h[#0],4h[#0]/5h[#0]")]
    [InlineData("4/5,6h[#0]/3h[#0],2h[#0]/7h[#0],8h[#0]/1h[#0]")]
    [InlineData("1h[#0]/5h[#0],2h[#0]/6h[#0],3h[#0]/7h[#0],4h[#0.25]/8h[#0.25]")]
    public void ZeroLengthHoldsKeepBothOuterSweepsContinuous(string keys)
    {
        var chart = SimaiParser.ParseChart($"(220){{32}}{keys},E", first: 1.003);
        var segment = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)));
        Assert.Equal(PatternKind.ChordStream, segment.Kind);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Button, s.Channel));
        var lanes = plan.Strokes.GroupBy(s => s.Hand).ToArray();
        Assert.Equal(2, lanes.Length);
        foreach (var lane in lanes)
        {
            Assert.Equal(4, lane.Count());
            foreach (var (from, to) in lane.Zip(lane.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        }
    }

    [Theory]
    [InlineData("1/8,2,3", 1)]
    [InlineData("1/8,7,6", 8)]
    [InlineData("2/4,5,6", 4)]
    [InlineData("7/5,4,3", 5)]
    public void ShortOuterSweepStartsFromTheMovingSideOfTheChord(string keys, int start)
    {
        var chart = SimaiParser.ParseChart($"(110){{64}}{keys},E", first: 1.003);
        var segment = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)));
        Assert.Equal(PatternKind.ChordSweep, segment.Kind);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var first = chart.Notes.Single(n => n.StartPosition == start);
        var sweep = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(first.Id, sweep[2].SweepFromNoteId);
        Assert.Equal(sweep[2].NoteId, sweep[3].SweepFromNoteId);
        Assert.NotEqual(sweep[0].Hand, sweep[1].Hand);
        Assert.All(sweep, s => Assert.Equal(InputChannel.Button, s.Channel));
    }

    [Fact]
    public void AZeroLengthHoldLapCanUseTheSameScreenRouteAsTaps()
    {
        var chart = SimaiParser.ParseChart("(264){32}5h[#0],6h[#0],7h[#0],8h[#0],1h[#0],2h[#0],3h[#0],4h[#0],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.Single(plan.Strokes.Select(s => s.Hand).Distinct());
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Touch, s.Channel));
        Assert.All(plan.Results, e => Assert.Equal(NoteKind.Hold, e.Note.Kind));
    }

    [Fact]
    public void APositiveHoldInTheMiddleStopsTheSweep()
    {
        var chart = SimaiParser.ParseChart("(220){32}1/8,2h[#0]/7h[#0],3h[#0.2]/6h[#0],4h[#0]/5h[#0],E", first: 1);
        var segments = PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart));
        Assert.Equal(6, segments[0].Demands.Count);
        Assert.Equal(2, segments[1].Demands.Count);
    }
}
