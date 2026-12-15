using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanDualSweepTests
{
    [Theory]
    [InlineData("8,1/7,2/6,3/5,4", "0.056818", 1.003)]
    [InlineData("1,8/2,3/7,6/4,5", "0.052", 1.001)]
    [InlineData("3,2/4,1/5,8/6,7", "0.060", 1.002)]
    [InlineData("1,2/6,3/7,4/8,5", "0.055", 1.004)]
    public void SingleEndsDoNotTurnOneLaneOfAPairedSweepIntoAccompaniment(string keys, string step, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}{keys},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Button, s.Channel));
        var middle = plan.Strokes.Where(s => chart.Notes[s.NoteId].Time > chart.Notes[0].Time &&
            chart.Notes[s.NoteId].Time < chart.Notes[^1].Time).GroupBy(s => s.Hand).ToArray();
        Assert.Equal(2, middle.Length);
        foreach (var lane in middle)
        {
            Assert.Equal(3, lane.Count());
            foreach (var (from, to) in lane.Zip(lane.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        }
    }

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
        PlanAssert.Solved(plan);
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
        PlanAssert.Solved(plan);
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
    [InlineData("1/7h[#0.19],2,3", 1)]
    [InlineData("7h[#0.19]/1,2,3", 1)]
    [InlineData("2h[#0.19]/8,7,6", 8)]
    [InlineData("3/8bh[#0.19],4,5b", 3)]
    public void ShortOuterSweepStartsFromTheMovingSideOfTheChord(string keys, int start)
    {
        var chart = SimaiParser.ParseChart($"(110){{64}}{keys},E", first: 1.003);
        var segment = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)));
        Assert.Equal(PatternKind.ChordSweep, segment.Kind);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var first = chart.Notes.Single(n => n.StartPosition == start);
        var sweep = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(first.Id, sweep[2].SweepFromNoteId);
        Assert.Equal(sweep[2].NoteId, sweep[3].SweepFromNoteId);
        Assert.NotEqual(sweep[0].Hand, sweep[1].Hand);
        Assert.All(sweep, s => Assert.Equal(InputChannel.Button, s.Channel));
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("0.01744", 1)]
    [InlineData("0.01744", -1)]
    public void ShortHoldsCanKeepContactWhileCircling(string duration, int direction)
    {
        var keys = Enumerable.Range(0, 8).Select(i => $"{(12 + i * direction) % 8 + 1}h[#{duration}]");
        var chart = SimaiParser.ParseChart($"(264){{32}}{string.Join(',', keys)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.Single(plan.Strokes.Select(s => s.Hand).Distinct());
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Touch, s.Channel));
        Assert.All(plan.Results, e => Assert.Equal(NoteKind.Hold, e.Note.Kind));
    }

    [Theory]
    [InlineData("1b/5,2/6,3/7,4/8,5/1h[#0.38],6,7,8,,2,3,4,5,6,7,8")]
    [InlineData("4/8,3/7,2/6,1/5,4h[#0.38]/8,7,6,5,,3,2,1,8,7,6,5")]
    public void PairedSweepCanEnterTheScreenBeforeTheOtherHandStopsOnAHold(string keys)
    {
        var chart = SimaiParser.ParseChart($"(222){{#0.028}}{keys},E", first: 1.00118);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var held = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        Assert.Equal(InputChannel.Button, held.Channel);
        var moving = plan.Strokes.Where(s => s.Hand != held.Hand).ToArray();
        Assert.Equal(chart.Notes[0].Time, chart.Notes[moving[0].NoteId].Time);
        Assert.All(moving, s => Assert.Equal(InputChannel.Touch, s.Channel));
        foreach (var (a, b) in moving.Zip(moving.Skip(1))) Assert.Equal(a.NoteId, b.SweepFromNoteId);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
    }

    [Theory]
    [InlineData("0.028", "0.042")]
    [InlineData("0.027", "0.0405")]
    public void FastDoubleSweepReservesTimeForBothLastKeys(string step, string lead)
    {
        var chart = SimaiParser.ParseChart(
            $"(222){{#{lead}}}4/6,5/7,6/8,7,8,1,{{#{step}}}2/6,3/7,4/8,1h[#2]/5,E", first: 1.00118);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 12, VerificationCandidates = 1 });
        PlanAssert.Solved(plan);
        Assert.All(plan.Strokes, stroke => Assert.Equal(InputChannel.Touch, stroke.Channel));
        Assert.Equal([6,7,8,6,7,8,1], plan.Strokes.Where(s => s.Hand == HandSide.Left).Select(s => chart.Notes[s.NoteId].StartPosition));
        Assert.Equal([4,5,6,7,8,1,2,3,4,5], plan.Strokes.Where(s => s.Hand == HandSide.Right).Select(s => chart.Notes[s.NoteId].StartPosition));
        var tail = plan.Strokes.Where(s => chart.Notes[s.NoteId].Time == chart.Notes[^1].Time).ToArray();
        Assert.Equal(2, tail.Length);
        Assert.NotEqual(tail[0].Hand, tail[1].Hand);
        Assert.All(tail, s => Assert.NotNull(s.SweepFromNoteId));
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
    }

    [Fact]
    public void ASustainedHoldInTheMiddleStopsTheSweep()
    {
        var chart = SimaiParser.ParseChart("(220){32}1/8,2h[#0]/7h[#0],3h[#0.2]/6h[#0],4h[#0]/5h[#0],E", first: 1);
        var segments = PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart));
        Assert.Equal(6, segments[0].Demands.Count);
        Assert.Equal(2, segments[1].Demands.Count);
    }
}
