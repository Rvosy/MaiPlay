using System.Globalization;
using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanRepetitionPlanningTests
{
    private const int StrikeCount = 16;

    [Theory]
    [InlineData("14.0", "0.084", true)]
    [InlineData("14+", "0.084", true)]
    [InlineData("14.0", "0.168", false)]
    [InlineData("15.0", "0.168", false)]
    public void MovingPairsFollowTempoRegardlessOfLevel(string level, string step, bool fast)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{step}}}8,8,2,2,4,4,6,6,E", first: 1.003, level: level);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        if (fast)
        {
            var hands = TapHands(plan, 8);
            for (var i = 1; i < hands.Length; i++)
                Assert.Equal(i % 2 == 1, hands[i] == hands[i - 1]);
        }
        else
        {
            Assert.DoesNotContain(plan.Strokes, s => s.Method == "alternating-pairs");
            Assert.All(plan.Strokes, s => Assert.Equal(HandTechnique.Strike, s.Technique));
        }
    }

    [Theory]
    [InlineData("6,6,8,8,1,1,3,3,5,5,4,4", HandSide.Left)]
    [InlineData("3,3,1,1,8,8,6,6,4,4,5,5", HandSide.Right)]
    public void FastMovingPairsAlternateAsWholeGroups(string notes, HandSide first)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(177.6){{16}}{notes},E", first: 1.003));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 12);
        Assert.Equal(first, hands[0]);
        for (var i = 1; i < hands.Length; i++)
            Assert.Equal(i % 2 == 1, hands[i] == hands[i - 1]);
    }

    [Theory]
    [InlineData("7,6,7,5,7,6,7,6,7,8,7,6,7", HandSide.Left)]
    [InlineData("2,3,2,4,2,3,2,3,2,1,2,3,2", HandSide.Right)]
    public void NearHandKeepsUpperAxisWhenFirstTwoKeysAreVertical(string notes, HandSide upper)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(177.6){{12}}{notes},E", first: 1.003));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 13);
        for (var i = 0; i < hands.Length; i++) Assert.Equal(i % 2 == 0, hands[i] == upper);
    }

    [Theory]
    [InlineData("1,4,1,4,2,4,2,4,3,4,3,4,4,4,4,4,5,4,6,4,7,4,8,4", HandSide.Right)]
    [InlineData("8,5,8,5,7,5,7,5,6,5,6,5,5,5,5,5,4,5,3,5,2,5,1,5", HandSide.Left)]
    [InlineData("5,5,5,3,5,5,5,2,5,5,5", HandSide.Left)]
    [InlineData("4,4,4,6,4,4,4,7,4,4,4", HandSide.Right)]
    public void PassingThroughTheAxisKeepsTheBeat(string notes, HandSide first)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(178){{16}}{notes},E", first: 1.003));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, plan.Chart.Notes.Count);
        Assert.Equal(first, hands[0]);
        Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    [Theory]
    [InlineData("{4}1bh[4:1],{12}8$-4[4:8],7,6,7,6,7,5,7,6,7,6,7,8,7,6,7,6,7,5,7,6,7,,,,,,,3,3,4/2h[4:1]", 8, 20)]
    [InlineData("{12}3,3,{4}2h[4:1]/4,{12}1$-5[4:4],2,3,2,3,2,4,2,3,2,3,2,1,,,,,,1b/5", 10, 16)]
    public void FreeHandJoinsAxisBetweenSlideContacts(string notes, int start, int end)
    {
        var chart = SimaiParser.ParseChart($"(177.6){notes},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var middle = plan.Strokes.Where(s => s.NoteId >= start && s.NoteId <= end && s.Channel == InputChannel.Button).ToArray();
        Assert.Equal(end - start + 1, middle.Length);
        Assert.All(middle.Zip(middle.Skip(1)), pair => Assert.NotEqual(pair.First.Hand, pair.Second.Hand));
    }

    [Fact]
    public void FixedBeatSurvivesChordsOnBothSides()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(178){8}6/4,4/5,4,4/3,4,4/7,4,1/4,4,4,E", first: 1));
        PlanAssert.Solved(plan);
        var axis = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].StartPosition == 4).ToArray();
        Assert.Equal(10, axis.Length);
        Assert.Single(axis.Select(s => s.Hand).Distinct());
    }

    [Fact]
    public void IsolatedBreakBurstCanSplitBeforeAChord()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(178){4}1b/5,{16}8b,8b,8b,8b,1/7,E", first: 1));
        PlanAssert.Solved(plan);
        var burst = TapHands(plan, 8)[2..6];
        Assert.All(burst.Zip(burst.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    // 三连分别取低于单手间隔一半、可交替和接近单手间隔的速度，另测持续纵连。
    public static TheoryData<double, int, int> FastRepeatCases => new()
    {
        { .06, 1, 3 }, { .081081, 3, 3 }, { .1, 5, 3 }, { .111, 7, 3 }, { .124, 3, 3 },
        { .06, 7, StrikeCount }, { .081081, 3, StrikeCount }, { .12, 1, StrikeCount }, { .124, 5, StrikeCount }
    };

    [Theory]
    [InlineData("0.03125", 2, 3)]
    [InlineData("0.05", 5, 4)]
    [InlineData("0.06", 1, 8)]
    [InlineData("0.0625", 8, 7)]
    public void RapidTrillKeepsEachHandOnItsOwnKey(string interval, int a, int b)
    {
        var notes = Enumerable.Range(0, 13).Select(i => i % 2 == 0 ? a : b);
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{#{interval}}}{string.Join(',', notes)},E", first: 1.003));
        PlanAssert.Solved(plan);
        Assert.Equal(13, plan.Strokes.Count);
        Assert.Equal(2, plan.Strokes.Select(s => s.Hand).Distinct().Count());
        foreach (var lane in plan.Strokes.GroupBy(s => plan.Chart.Notes[s.NoteId].StartPosition))
            Assert.Single(lane.Select(s => s.Hand).Distinct());
    }

    [Fact]
    public void SustainedTouchTakesPriorityOverAlternation()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){#0.09}Ch[#1],1,2,1,2,1,2,E", first: 1));
        PlanAssert.Solved(plan);
        var hold = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        Assert.All(TapHands(plan, 6), hand => Assert.NotEqual(hold.Hand, hand));
    }

    [Theory]
    [InlineData("0.05", 1)]
    [InlineData("0.05555556", -1)]
    public void MovingIntoARapidTrillDoesNotCauseThreeStrikesOnOneHand(string interval, int direction)
    {
        foreach (var start in Enumerable.Range(0, 8))
        {
            var keys = new[] { 2, 0, 1, 0, 1, 0, 1 }.Select(offset => (start + 8 + direction * offset) % 8 + 1);
            var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{string.Join(',', keys)},E", first: 1.003);
            var plan = HumanPlanner.Plan(chart);
            PlanAssert.Solved(plan);
            var hands = TapHands(plan, 7);
            Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        }
    }

    [Theory]
    [InlineData(147, 1.001, "5,,2,3,2,6,7,6,,2")]
    [InlineData(154, 1.003, "1,,6,7,6,2,3,2,,8")]
    [InlineData(140, 1.002, "4,,7,6,7,3,2,3,,5")]
    public void BackToBackTrianglesAlternateThroughTheSideChange(int bpm, double first, string notes)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"({bpm}){{16}}{notes},E", first: first));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 8)[1..^1];
        Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    [Fact]
    public void IsolatedTriangleUsesTheFreeHandForTheMiddleBeat()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(150){16}2,3,2,E", first: 1.002));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 3);
        Assert.Equal(hands[0], hands[2]);
        Assert.NotEqual(hands[0], hands[1]);
    }

    [Fact]
    public void TriangleLeavesTheOtherHandOnItsHold()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(150){16}7h[2:1],,2,3,2,E", first: 1.003));
        PlanAssert.Solved(plan);
        var hold = plan.Strokes.Single(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        Assert.All(TapHands(plan, 3), hand => Assert.NotEqual(hold.Hand, hand));
    }

    [Theory]
    [InlineData("3,4,3", "6,5,6")]
    [InlineData("6,5,6", "3,4,3")]
    public void ShortReversalsCanAlternateOutsideATrill(string first, string second)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.046}}{first},,{second},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 6);
        foreach (var group in hands.Chunk(3))
        {
            Assert.NotEqual(group[0], group[1]);
            Assert.Equal(group[0], group[2]);
        }
    }

    [Fact]
    public void WaitingForASlowSlideLeavesBothHandsAvailableForTheMovingAxis()
    {
        var chart = SimaiParser.ParseChart(
            "(188){4}1p8[8:17],,,{16}4,5,4,5,3,5,3,5,3,4,3,4,2,4,2,4,2,3,2,3,1,,,,,,,,6,2,8,4,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var during = plan.Strokes.Where(s => s.Start > slide.SlideStartTime && s.Start < slide.EndTime &&
            chart.Notes[s.NoteId].Kind == NoteKind.Tap).ToArray();
        Assert.Equal(21, during.Length);
        Assert.All(during.Zip(during.Skip(1)), pair => Assert.NotEqual(pair.First.Hand, pair.Second.Hand));
    }

    [Theory]
    [InlineData("0.111111111", "3,3,3,1,1,1,7,7,7,5,5,5,3,3,3", 3)]
    [InlineData("0.109489051", "1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5", 4)]
    [InlineData("0.109489051", "1,1,8,8,2,2,7,7,5,5,2,2,4,4", 2)]
    public void NeighbouringJacksKeepEachColumnOnOneHand(string interval, string notes, int length)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{notes},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        foreach (var column in TapHands(plan, chart.Notes.Count).Chunk(length))
            Assert.Single(column.Distinct());
    }

    [Theory]
    [InlineData("4/6", true)]
    [InlineData("2/8", false)]
    public void EightRepeatedNotesCanSplitWhenBothHandsAreAlreadyNextToTheKey(string chord, bool split)
    {
        var chart = SimaiParser.ParseChart($"(137){{16}}{chord},,5,5,5,5,5,5,5,5,{chord},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, 12).Skip(2).Take(8).ToArray();
        Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.Equal(split, pair.First != pair.Second));
    }

    [Theory]
    [MemberData(nameof(FastRepeatCases))]
    public void FastSameKeyRepeatsAlternateHandsWhenBothAreAvailable(double interval, int key, int strikeCount)
    {
        var plan = HumanPlanner.Plan(RepeatedNotes(interval, key, strikeCount));
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, strikeCount);
        for (var i = 1; i < hands.Length; i++)
            Assert.True(hands[i - 1] != hands[i], $"Strike {i + 1} repeated {hands[i]}; sequence: {string.Join(", ", hands)}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void AlternatingHandsStayOnSeparatePartsOfOneButton(int key)
    {
        var plan = HumanPlanner.Plan(RepeatedNotes(.042, key, 17), new HumanPlannerOptions { PinchDelaySeconds = 0 });
        PlanAssert.Solved(plan);
        var motion = new PlayerMotion(plan.Replay);
        var axis = SlidePath.ButtonPosition(key);
        var centre = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
        foreach (var stroke in plan.Strokes)
        {
            var pose = plan.Replay.PoseAt(stroke.Hand, stroke.Start)!;
            Assert.Equal(stroke.Hand == HandSide.Left, pose.Position.X < centre.X);
            Assert.Equal(4, pose.Contacts.Count);
            foreach (var c in pose.Contacts)
            {
                var p = new ChartPoint(pose.Position.X + c.Offset.X, pose.Position.Y + c.Offset.Y);
                Assert.Equal(key.ToString(), Assert.Single(ContactMapper.AreasAt(c.Channel, p, c.Radius)));
                var projected = CabinetGeometry.ButtonFace(p);
                var radius = c.Radius * CabinetGeometry.ButtonFaceRadius / CabinetGeometry.ButtonRadius;
                var lateral = projected.X * axis.Y - projected.Y * axis.X;
                var radial = projected.X * axis.X + projected.Y * axis.Y - CabinetGeometry.ButtonFaceRadius;
                // 按机台键帽宽 .448、高 .337 检查整块指腹，传感器命中不代表没有伸出键帽。
                Assert.True(Math.Abs(lateral) + radius <= .448 / 2);
                Assert.True(Math.Abs(radial) + radius <= .337 / 2);
            }
            var arms = motion.At(stroke.Start);
            var arm = stroke.Hand == HandSide.Left ? arms.Left : arms.Right;
            var pad = PanelSpace.Local(arm.Palm + arm.FingerDirection * ArmPose.FingerLength);
            var face = CabinetGeometry.ButtonFace(pose.Position);
            Assert.Equal(face.X, pad.X, 5);
            Assert.Equal(-face.Y, pad.Y, 5);
            Assert.Equal(arm.FingerDrop + ArmPose.FingerRadius * PlayerMotion.Unit, pad.Z, 5);
        }
        for (var t = plan.Strokes[1].Start; t < plan.Strokes[^2].End; t += PlaybackSession.LogicStep)
            Assert.False(PlayerMotion.Overlap(motion.At(t)), $"Key {key} at {t:F4}s");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void SlowSameKeyRepeatsCanStayOnOneHand(int key)
    {
        var plan = HumanPlanner.Plan(RepeatedNotes(.2, key));
        PlanAssert.Solved(plan);
        Assert.Single(TapHands(plan).Distinct());
        var centre = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
        Assert.All(plan.Strokes, s => Assert.Equal(centre, plan.Replay.PoseAt(s.Hand, s.Start)!.Position));
    }

    [Theory]
    [InlineData(.12, .125, 1)]
    [InlineData(.12, .125, 5)]
    [InlineData(.16, .2, 3)]
    [InlineData(.16, .2, 7)]
    public void MixedSpeedRepeatsAlternateInsideFastBurstsUsingTheConfiguredInterval(double fastInterval, double preferredInterval, int key)
    {
        const int count = 18;
        var notes = Enumerable.Range(0, count).Select(i =>
            $"{key}{{#{(i % 3 == 2 ? .25 : fastInterval).ToString(CultureInfo.InvariantCulture)}}}");
        var chart = SimaiParser.ParseChart($"(120){string.Join(',', notes)},E", first: 1);
        var model = new HumanMotionModel(preferredStrikeIntervalSeconds: preferredInterval);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        PlanAssert.Solved(plan);
        var hands = TapHands(plan, count);
        for (var i = 1; i < hands.Length; i++)
        {
            if (i % 3 == 0) Assert.Equal(hands[i - 1], hands[i]);
            else Assert.NotEqual(hands[i - 1], hands[i]);
        }
    }

    [Theory]
    [MemberData(nameof(FastRepeatCases))]
    public void FastRepeatsUseOneHandWhenTheOtherMustKeepATouchHold(double interval, int key, int strikeCount)
    {
        var plan = HumanPlanner.Plan(RepeatedNotes(interval, key, strikeCount, touchHold: true));
        PlanAssert.Solved(plan);
        var hold = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        Assert.All(TapHands(plan, strikeCount), hand => Assert.NotEqual(hold.Hand, hand));
    }

    private static Chart RepeatedNotes(double interval, int key, int strikeCount = StrikeCount, bool touchHold = false)
    {
        var notes = string.Join(',', Enumerable.Repeat(key, strikeCount));
        var hold = touchHold ? $"Ch[#{(strikeCount * interval + .5).ToString(CultureInfo.InvariantCulture)}]/" : "";
        return SimaiParser.ParseChart($"(120){{#{interval.ToString(CultureInfo.InvariantCulture)}}}{hold}{notes},E", first: 1);
    }

    private static HandSide[] TapHands(HandPlan plan, int strikeCount = StrikeCount)
    {
        var taps = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Tap)
            .OrderBy(s => plan.Chart.Notes[s.NoteId].Time).Select(s => s.Hand).ToArray();
        Assert.Equal(strikeCount, taps.Length);
        return taps;
    }
}
