using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanRotationTests
{
    [Theory]
    [InlineData("5,4,3,2,5,4,3,2,1/5b$<8[0.338##0.169]", "0.04223", 1.003)]
    [InlineData("1,2,3,4,1,2,3,4,5/1b$<6[0.338##0.169]", "0.045", 1.001)]
    public void RepeatedArcsStayOnScreenThroughTheChordWithAStar(string keys, string interval, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{keys},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var arcs = plan.Strokes.Where(s => chart.Notes[s.NoteId] is { Kind: NoteKind.Tap, IsStar: false }).ToArray();
        Assert.Equal(9, arcs.Length);
        Assert.All(arcs, s => Assert.Equal(InputChannel.Touch, s.Channel));
        Assert.NotEqual(arcs[3].Hand, arcs[4].Hand);
        foreach (var arc in new[] { arcs[..4], arcs[4..] })
            foreach (var (from, to) in arc.Zip(arc.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
    }

    [Theory]
    [InlineData("1,2,3,4,5/1,6,7,8,1$>5[0.675##0.338]/5", 1.002)]
    [InlineData("8,7,6,5,4/8,3,2,1,8$<4[0.675##0.338]/4", 1.004)]
    public void ScreenSweepContinuesPastAnAccompanimentToTheStarHead(string keys, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.056}}{keys},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var head = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId] is { Kind: NoteKind.Tap, IsStar: true });
        var lane = plan.Strokes.Where(s => s.Hand == head.Hand && chart.Notes[s.NoteId].Kind == NoteKind.Tap).ToArray();
        Assert.Equal(9, lane.Length);
        Assert.All(lane, s => Assert.Equal(InputChannel.Touch, s.Channel));
        foreach (var (from, to) in lane.Zip(lane.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
    }

    [Theory]
    [InlineData(1, 1, "0.030", 1.003)]
    [InlineData(6, -1, "0.036", 1.001)]
    public void FastRotationCanSettleOnOneOfTwoHolds(int start, int direction, string interval, double first)
    {
        int Key(int i) => (start - 1 + i * direction + 16) % 8 + 1;
        var lap = string.Join(',', Enumerable.Range(1, 15).Select(Key));
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{Key(0)}/{Key(-1)},{lap}," +
            $"{Key(0)}h[#0.3]/{Key(4)}h[#0.3],E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var held = plan.Strokes.Single(s => s.NoteId == chart.Notes.Count - 2);
        Assert.All(plan.Strokes.Where(s => s.Hand == held.Hand), s => Assert.Equal(InputChannel.Touch, s.Channel));
        Assert.Equal(17, plan.Strokes.Count(s => s.Hand == held.Hand));
        Assert.Contains(plan.Replay.PoseAt(held.Hand, held.Start + .15)!.Contacts, c => c.Channel == InputChannel.Touch);
    }

    [Theory]
    [InlineData(2, 1, "0.0564", 1.001)]
    [InlineData(7, -1, "0.070", 1.003)]
    public void RepeatedChordsLeaveOneHandFreeToRotate(int start, int direction, string interval, double first)
    {
        int Key(int i) => (start - 1 + i * direction + 24) % 8 + 1;
        var beats = Enumerable.Range(0, 13).Select(i => (i % 6) switch
        {
            0 => $"{Key(i)}/{Key(i - 3)}h[#0]",
            2 => $"{Key(i - 5)}h[#0]/{Key(i)}",
            _ => Key(i).ToString()
        });
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{string.Join(',', beats)},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var sweep = plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Tap).ToArray();
        var hand = Assert.Single(sweep.Select(s => s.Hand).Distinct());
        Assert.All(sweep, s => Assert.Equal(InputChannel.Touch, s.Channel));
        foreach (var (from, to) in sweep.Zip(sweep.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        Assert.All(plan.Strokes.Except(sweep), s =>
        {
            Assert.NotEqual(hand, s.Hand);
            Assert.Equal(InputChannel.Button, s.Channel);
        });
    }

    [Fact]
    public void ComfortableUnaccompaniedLapStaysOnButtons()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){#0.070}7,6,5,4,3,2,1,8,7,E", first: 1.003));
        PlanAssert.Solved(plan);
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Button, s.Channel));
    }

    [Theory]
    [InlineData("0.035", InputChannel.Touch)]
    [InlineData("0.048", InputChannel.Button)]
    public void OffbeatTapsInfluenceTheChoiceWithoutForcingSlowLapsInside(string halfStep, InputChannel channel)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{halfStep}}}1,,2,7,3,,4,7,5,,6,3,7,,8,3,1,E", first: 1.002);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        // 起拍允许空手先接。检查随后八键保持连续，四个插拍均由另一手处理。
        var line = plan.Strokes.Where(s => s.NoteId != 0 && s.NoteId % 3 != 2).ToArray();
        Assert.Equal(8, line.Length);
        Assert.All(line, s => Assert.Equal(channel, s.Channel));
        if (channel == InputChannel.Touch)
        {
            var hand = Assert.Single(line.Select(s => s.Hand).Distinct());
            Assert.All(plan.Strokes.Where(s => s.NoteId % 3 == 2), s => Assert.NotEqual(hand, s.Hand));
            foreach (var (from, to) in line.Zip(line.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        }
    }

    [Theory]
    [InlineData("6,7,8,1", 1.003)]
    [InlineData("3,2,1,8", 1.001)]
    public void FingersRunAlongTheScreenEdgeWhileTheOtherHandHolds(string keys, double first)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.059}}4h[#1],,,{keys},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.Equal(InputChannel.Button, plan.Strokes.Single(s => s.NoteId == 0).Channel);
        VerifyScreenRotation(plan, 1);
    }

    [Fact]
    public void VeryFastSweepOnlyMovesOutAsFarAsItsAngularSpeedAllows()
    {
        var chart = SimaiParser.ParseChart("(120){#0.0225}3,2,1,8,7,6,5,E", first: 1.002);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var model = new HumanMotionModel();
        var limit = .0225 * model.MaxSpeedMillimetersPerSecond / (model.Geometry.JudgementRadiusMillimeters * Math.PI / 4);
        var frames = plan.Replay.TrackFor(plan.Strokes[0].Hand)!.Frames;
        Assert.All(frames.Where(f => f.Time >= plan.Strokes[0].Start && f.Time <= plan.Strokes[^1].Start),
            f => Assert.InRange(f.Position.DistanceTo(default), .8, limit + 1e-8));
    }

    [Theory]
    [InlineData(257, -1, 4)]
    [InlineData(264, 1, 6)]
    [InlineData(280, -1, 8)]
    public void AcceleratingAcrossSeveralLapsKeepsOnlyTheFastFinishOnScreen(int bpm, int direction, int start)
    {
        string Key(int i) => ((start - 1 + i * direction + 64) % 8 + 1).ToString();
        var slow = string.Join(',', Enumerable.Range(0, 8).Select(Key));
        var fast = string.Join(',', Enumerable.Range(8, 17).Select(Key));
        var chart = SimaiParser.ParseChart($"({bpm}){{8}}{slow},{{32}}{fast},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.All(plan.Strokes.Take(8), stroke => Assert.Equal(InputChannel.Button, stroke.Channel));
        VerifyScreenRotation(plan, 8);
    }

    [Theory]
    [InlineData("0.02840909", "1,2,3,4,5,6,7")]
    [InlineData("0.04223", "2,3,4,5,6")]
    [InlineData("0.02840909", "1,2,3,4,5,6,7,8,1")]
    [InlineData("0.0281", "7,6,5,4,3,2,1,8,7")]
    public void QuickArcsAndCirclesUseTheSensorRingWithoutTheButtons(string interval, string keys)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        VerifyScreenRotation(plan, 0);
    }

    [Theory]
    [InlineData(185, InputChannel.Touch)]
    [InlineData(180, InputChannel.Touch)]
    [InlineData(115, InputChannel.Button)]
    public void SweepIntoAChordKeepsItsChannelAcrossTheLastStep(int bpm, InputChannel channel)
    {
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}1,2,3,4,5,6,7,8,1/5,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var lap = plan.Strokes.Where(s => s.NoteId < 9).OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(9, lap.Length);
        Assert.All(lap, stroke => Assert.Equal(channel, stroke.Channel));
        Assert.All(lap.Skip(1), stroke => Assert.Equal(stroke.NoteId - 1, stroke.SweepFromNoteId));
        var partner = plan.Strokes.Single(s => s.NoteId == 9);
        Assert.NotEqual(lap[0].Hand, partner.Hand);
        Assert.Equal(InputChannel.Button, partner.Channel);
    }

    [Fact]
    public void InfeasibleLapsDoNotLinkRepeatedButtonsAcrossAMissedLap()
    {
        // 慢速入场使后段走混合接力。任一手跳过一整圈再落同键，必须先有释放边沿。
        var chart = SimaiParser.ParseChart("(120){#0.115}5,6,7,8,{#0.018}1,2,3,4,5,6,7,8,1,2,3,4,5,6,7,8,1,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.False(plan.IsSolved);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        foreach (var stroke in plan.Strokes)
            if (stroke.SweepFromNoteId is { } previous)
                Assert.NotEqual(chart.Notes[previous].StartPosition, chart.Notes[stroke.NoteId].StartPosition);
    }

    private static void VerifyScreenRotation(HandPlan plan, int start)
    {
        PlanAssert.Solved(plan);
        Assert.Equal(plan.Chart.Notes.Count, plan.Strokes.Count);
        var rotation = plan.Strokes.Skip(start).ToArray();
        var hand = Assert.Single(rotation.Select(s => s.Hand).Distinct());
        Assert.Null(rotation[0].SweepFromNoteId);
        Assert.All(rotation, s =>
        {
            Assert.Equal(InputChannel.Touch, s.Channel);
            Assert.Equal(HandTechnique.Rotation, s.Technique);
        });
        foreach (var (from, to) in rotation.Zip(rotation.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        foreach (var frame in frames.Where(f => f.Time >= rotation[0].Start && f.Time <= rotation[^1].Start))
        {
            Assert.Contains(frame.Contacts, c => c.Channel == InputChannel.Touch);
            var outerEdge = frame.Contacts.Max(c => new ChartPoint(frame.Position.X + c.Offset.X,
                frame.Position.Y + c.Offset.Y).DistanceTo(default) + c.Radius);
            Assert.Equal(1, outerEdge, 6);
        }
    }
}
