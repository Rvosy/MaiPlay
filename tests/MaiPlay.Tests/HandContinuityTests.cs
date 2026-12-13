using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HandContinuityTests
{
    [Theory]
    [InlineData("0.06", 1, 2, 2)]
    [InlineData("0.081081081081", 7, 8, 3)]
    [InlineData("0.12", 8, 1, 7)]
    [InlineData("0.1", 3, 4, 4)]
    [InlineData("0.09", 2, 6, 5)]
    public void StationaryDoubleStrikesKeepTheirHandsAndReleaseBetweenHits(string interval, int a, int b, int count)
    {
        var notes = Enumerable.Range(0, count).Select(i => i % 2 == 0 ? $"{a}/{b}" : $"{b}/{a}");
        var plan = Solve($"(120){{#{interval}}}{string.Join(',', notes)},E");
        Assert.Equal(count * 2, plan.Strokes.Count);
        foreach (var lane in plan.Strokes.GroupBy(s => plan.Chart.Notes[s.NoteId].StartPosition))
        {
            var hand = Assert.Single(lane.Select(s => s.Hand).Distinct());
            foreach (var (previous, next) in lane.Zip(lane.Skip(1)))
            {
                Assert.True(previous.End < next.Start);
                Assert.Empty(plan.Replay.PoseAt(hand, previous.End)!.Contacts);
                Assert.NotEmpty(plan.Replay.PoseAt(hand, next.Start)!.Contacts);
            }
        }
    }

    [Theory]
    [InlineData("1-5[8:1]/2-5[8:1]", "1/2", "1b/2b", 1, 2)]
    [InlineData("8-4[8:1]/7-4[8:1]", "7/8", "8b/7b", 7, 8)]
    public void AStarBurstCanKeepBothKeysThroughTheBreakAndSlide(string heads, string taps, string breaks,
        int left, int right)
    {
        var plan = Solve($"(185){{16}}{heads},{taps},{taps},,{breaks},E");
        Assert.Equal(10, plan.Strokes.Count);
        foreach (var s in plan.Strokes)
            Assert.Equal(s.Hand == HandSide.Left ? left : right, plan.Chart.Notes[s.NoteId].StartPosition);
    }

    [Theory]
    [InlineData(185, false, false)]
    [InlineData(185, false, true)]
    [InlineData(185, true, false)]
    [InlineData(160, false, false)]
    [InlineData(160, true, false)]
    [InlineData(190, false, false)]
    [InlineData(190, true, false)]
    [InlineData(200, false, false)]
    [InlineData(210, true, false, true)]
    [InlineData(220, false, false, true)]
    [InlineData(240, true, false)]
    [InlineData(250, false, false, true)]
    [InlineData(260, true, false)]
    [InlineData(270, false, false, true)]
    [InlineData(160, false, false, true)]
    [InlineData(160, true, false, true)]
    public void GuidedEntryFollowsTheSweepThenThePhysicalSlideExit(int bpm, bool mirror, bool reorder, bool continueHold = false)
    {
        var passage = mirror
            ? "{8}2/1,7,{16}5/1,6/2,7/3,8/4,{4}5p1[8:1]/1p5[8:1],5<8[8:1]/1>4[8:1],5/1,8b/6h[16:3]"
            : reorder
                ? "{8}7/8,2,{16}8/4,7/3,2/6,5/1,{4}8q4[8:1]/4q8[8:1],8<5[8:1]/4>1[8:1],8/4,1b/3h[16:3]"
                : "{8}7/8,2,{16}4/8,3/7,2/6,1/5,{4}4q8[8:1]/8q4[8:1],4>1[8:1]/8<5[8:1],4/8,1b/3h[16:3]";
        // 追加对侧长按会改变后续占手，保留这组能区分提前换手与顺着滑尾接回的上下文。
        if (continueHold) passage += mirror ? "{16},,,3h[16:3],,,1" : "{16},,,6h[16:3],,,8";
        var plan = Solve($"({bpm}){passage},E");
        var chart = plan.Chart;
        Assert.Equal(chart.Notes.Count, plan.Strokes.Count);
        PlannedStroke Stroke(ChartNote n) => Assert.Single(plan.Strokes, s => s.NoteId == n.Id);
        var prefix = Stroke(chart.Notes[2]);
        Assert.Equal(mirror ? HandSide.Left : HandSide.Right, prefix.Hand);
        Assert.Equal(HandTechnique.Strike, prefix.Technique);
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).OrderBy(n => n.SlideStartTime).ToArray();
        Assert.Equal(4, slides.Length);
        foreach (var slide in slides)
        {
            var start = chart.Notes.Single(n => n.Kind == NoteKind.Tap && n.StartPosition == slide.StartPosition &&
                Math.Abs(n.Time - slide.SlideStartTime) < 1e-7);
            Assert.Equal(Stroke(start).Hand, Stroke(slide).Hand);
        }
        foreach (var slide in slides.Take(2))
        {
            var head = chart.Notes.Single(n => n.Kind == NoteKind.Tap && n.StartPosition == slide.StartPosition &&
                n.Time == slide.Time);
            var stroke = Stroke(head);
            Assert.NotNull(stroke.SweepFromNoteId);
            Assert.Equal(stroke.Hand, Stroke(slide).Hand);
            var outgoing = slides.Skip(2).Single(n => n.StartPosition == slide.EndPosition);
            Assert.Equal(stroke.Hand, Stroke(outgoing).Hand);
        }
    }

    [Fact]
    public void AirborneCrossingUsesTheHeightAtTheInstantHandsTradeSides()
    {
        var model = new HumanMotionModel();
        // 横向换位发生在四分之一处，起点、终点和中点均不能代表此时的纵向距离。
        Assert.True(model.CrossInFlight(new(-.25, 0), new(.75, 1.2), new(0, 0), new(0, 0)));
        Assert.False(model.CrossInFlight(new(-.25, 0), new(.75, 1.6), new(0, 0), new(0, 0)));
        Assert.False(model.CrossInFlight(new(-.25, 0), new(.75, 0), new(0, 0), new(1, 0)));
    }

    [Fact]
    public void SlideMustReleaseBeforeTheFirstSampleThatCanTriggerTheFollowingButton()
    {
        var aligned = 1 + HeadJudgements.EarlyInputWindow;
        Assert.Equal(1 - PlaybackSession.LogicStep, PlannerTimingFeedback.LastTickBeforeEarlyWindow(aligned), 10);
        Assert.Equal(1 - PlaybackSession.LogicStep, PlannerTimingFeedback.LastTickBeforeEarlyWindow(aligned + 5e-11), 10);
        Assert.Equal(1, PlannerTimingFeedback.LastTickBeforeEarlyWindow(aligned + .001), 10);
    }

    [Fact]
    public void QuickButtonToSlideTransfersHaveTimeToLiftTheFingersAndLandThePalm()
    {
        var chart = SimaiParser.ParseChart("(185){#0.243243243243}7-2[16:1],3-6[16:1]/7,3/8-5[16:1],4-1[16:1]/8,4,E",
            first: 1.189189189);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var model = new HumanMotionModel();
        foreach (var (strikeId, slideId) in new[] { (4, 1), (5, 3) })
        {
            var strike = Assert.Single(plan.Strokes, s => s.NoteId == strikeId);
            var slide = Assert.Single(plan.Strokes, s => s.NoteId == slideId);
            Assert.Equal(strike.Hand, slide.Hand);
            Assert.NotEmpty(plan.Replay.PoseAt(strike.Hand, strike.End - PlaybackSession.LogicStep)!.Contacts);
            var release = plan.Replay.PoseAt(strike.Hand, strike.End)!;
            Assert.Empty(release.Contacts);
            var palm = plan.Replay.PoseAt(slide.Hand, slide.Start)!;
            var travel = model.Geometry.DistanceMillimeters(CabinetGeometry.ButtonFace(release.Position), palm.Position);
            Assert.True(travel + model.HandBodyRadiusMillimeters <=
                (slide.Start - strike.End) * model.MaxSpeedMillimetersPerSecond + 1e-8);
        }
    }

    [Fact]
    public void SlideExitLeavesRoomToReachTheButtonFace()
    {
        var chart = SimaiParser.ParseChart("(185){8}6,8<5[0.5##0.162162162162],4,8,{16}3,2,1pp3[16:1]/5pp7[16:1],,,1b/5b,E",
            first: 1.216216216);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slide = Assert.Single(plan.Strokes, s => s.NoteId == 2);
        var button = Assert.Single(plan.Strokes, s => s.NoteId == 9);
        Assert.Equal(slide.Hand, button.Hand);
        var exit = plan.Replay.PoseAt(slide.Hand, slide.End)!;
        Assert.Empty(exit.Contacts);
        var landing = plan.Replay.PoseAt(button.Hand, button.Start)!;
        var model = new HumanMotionModel();
        var travel = model.Geometry.DistanceMillimeters(exit.Position, CabinetGeometry.ButtonFace(landing.Position));
        Assert.True(travel + model.HandBodyRadiusMillimeters <=
            (button.Start - slide.End) * model.MaxSpeedMillimetersPerSecond + 1e-8);
    }

    [Fact]
    public void AFreeOpeningStrikeDoesNotChangeTheDirectionOfEitherLane()
    {
        var chart = SimaiParser.ParseChart("(185){8}2,{16}4/8,3/7,2/6,1/5,E", first: 1);
        var segment = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)));
        var candidates = TechniqueCandidates.For(segment);
        Assert.Contains(candidates, c => c.SweepDirections?[0] == -1);
        var detached = candidates.Where(c => c.SweepDirections?[0] == 0).ToArray();
        Assert.Equal(2, detached.Length);
        foreach (var c in detached)
        {
            Assert.Null(c.Hands[0]);
            Assert.All(c.SweepDirections!.Skip(1), direction => Assert.Equal(-1, direction));
            Assert.NotEqual(c.Hands[1], c.Hands[2]);
        }
    }

    [Theory]
    [InlineData("{4}1?-5[8:1],1")]
    [InlineData("{4}1-5[8:1]*-6[8:1],1")]
    [InlineData("{4}1w5[8:1],1")]
    [InlineData("{8}1-5[8:1],2,1")]
    [InlineData("{4}1-5[8:1],1/1")]
    [InlineData("{4}1-5[8:1],2")]
    public void AGuideRequiresAnUnambiguousHeadAndAnImmediateMatchingStrike(string passage)
    {
        var chart = SimaiParser.ParseChart($"(120){passage},E", first: 1);
        Assert.Contains(chart.Notes, n => n.Kind == NoteKind.Slide);
        var links = HandContinuity.Compile(GameplayDemandCompiler.Compile(chart));
        Assert.All(links.Values, step => Assert.Null(step.Lead));
    }

    [Fact]
    public void AFreeHandCanStillTakeOverFastSingleKeyRepeats()
    {
        var plan = Solve("(120){#0.08}1,1,1,1,1,E");
        Assert.Equal(5, plan.Strokes.Count);
        foreach (var (a, b) in plan.Strokes.Zip(plan.Strokes.Skip(1)))
            Assert.NotEqual(a.Hand, b.Hand);
    }

    private static HandPlan Solve(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1.003));
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Source} {e.Grade}")));
        return plan;
    }
}
