using System.Globalization;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class HumanRepetitionPlanningTests
{
    private const int StrikeCount = 16;

    public static IEnumerable<object[]> FastRepeatCases()
    {
        foreach (var interval in new[] { .06, .081081, .1, .111, .12, .124 })
            foreach (var key in new[] { 1, 3, 5, 7 })
                foreach (var strikeCount in new[] { 3, StrikeCount })
                    yield return [interval, key, strikeCount];
    }

    public static IEnumerable<object[]> MixedRepeatCases()
    {
        foreach (var (fastInterval, preferredInterval) in new[] { (.12, .125), (.16, .2) })
            foreach (var key in new[] { 1, 3, 5, 7 })
                yield return [fastInterval, preferredInterval, key];
    }

    [Theory]
    [InlineData("0.03125", 2, 3)]
    [InlineData("0.05", 5, 4)]
    [InlineData("0.06", 1, 8)]
    [InlineData("0.0625", 8, 7)]
    public void RapidTrillKeepsEachHandOnItsOwnKey(string interval, int a, int b)
    {
        var notes = Enumerable.Range(0, 13).Select(i => i % 2 == 0 ? a : b);
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(120){{#{interval}}}{string.Join(',', notes)},E", first: 1.003));
        Verify(plan);
        Assert.Equal(13, plan.Strokes.Count);
        Assert.Equal(2, plan.Strokes.Select(s => s.Hand).Distinct().Count());
        foreach (var lane in plan.Strokes.GroupBy(s => plan.Chart.Notes[s.NoteId].StartPosition))
            Assert.Single(lane.Select(s => s.Hand).Distinct());
    }

    [Fact]
    public void SustainedTouchTakesPriorityOverAlternation()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){#0.09}Ch[#1],1,2,1,2,1,2,E", first: 1));
        Verify(plan);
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
            Verify(plan);
            var hands = TapHands(plan, 7);
            Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        }
    }

    [Theory]
    [InlineData("3,4,3", "6,5,6")]
    [InlineData("6,5,6", "3,4,3")]
    public void ShortReversalsCanAlternateOutsideATrill(string first, string second)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.046}}{first},,{second},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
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
        Verify(plan);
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
        Verify(plan);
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
        Verify(plan);
        var hands = TapHands(plan, 12).Skip(2).Take(8).ToArray();
        Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.Equal(split, pair.First != pair.Second));
    }

    [Theory]
    [MemberData(nameof(FastRepeatCases))]
    public void FastSameKeyRepeatsAlternateHandsWhenBothAreAvailable(double interval, int key, int strikeCount)
    {
        var plan = HumanPlanner.Plan(RepeatedNotes(interval, key, strikeCount));
        Verify(plan);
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
        Verify(plan);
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
                Assert.True(Math.Abs(lateral) + radius <= CabinetModel.ButtonFace.Width / 2);
                Assert.True(Math.Abs(radial) + radius <= CabinetModel.ButtonFace.Height / 2);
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
        Verify(plan);
        Assert.Single(TapHands(plan).Distinct());
        var centre = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
        Assert.All(plan.Strokes, s => Assert.Equal(centre, plan.Replay.PoseAt(s.Hand, s.Start)!.Position));
    }

    [Theory]
    [MemberData(nameof(MixedRepeatCases))]
    public void MixedSpeedRepeatsAlternateInsideFastBurstsUsingTheConfiguredInterval(double fastInterval, double preferredInterval, int key)
    {
        const int count = 18;
        var notes = Enumerable.Range(0, count).Select(i =>
            $"{key}{{#{(i % 3 == 2 ? .25 : fastInterval).ToString(CultureInfo.InvariantCulture)}}}");
        var chart = SimaiParser.ParseChart($"(120){string.Join(',', notes)},E", first: 1);
        var model = new HumanMotionModel(preferredStrikeIntervalSeconds: preferredInterval);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Verify(plan);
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
        Verify(plan);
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

    private static void Verify(HandPlan plan)
    {
        Assert.True(plan.AllCriticalPerfect, string.Join("; ", plan.Errors.Select(e => $"{e.Note.Source}: {e.Grade} ({e.DifferenceSeconds:F4})")));
        Assert.Empty(plan.Gaps);
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(plan.Chart.Notes.Count, results.Length);
        Assert.All(results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        Assert.Equal(plan.DXScore, session.DXScore);
    }
}
