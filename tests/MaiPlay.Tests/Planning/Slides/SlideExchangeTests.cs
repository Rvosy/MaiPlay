using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class SlideExchangeTests
{
    private readonly HumanMotionModel _model = new();

    [Theory]
    [InlineData(264, 1.003, "1$-5[8:1],7,1,7,1$-4[8:1],8,1,8,1$-3[8:1],5,1,5", HandSide.Right)]
    [InlineData(252, 1.001, "8$-4[8:1],2,8,2,8$-5[8:1],1,8,1,8$-6[8:1],4,8,4", HandSide.Left)]
    public void RepeatedStraightSlidesKeepTheHeadAndRestrikeTogether(int bpm, double start, string keys, HandSide hand)
    {
        var chart = SimaiParser.ParseChart($"({bpm}){{8}}{keys},E", first: start);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var taps = plan.Strokes.Where(s => s.Channel == InputChannel.Button)
            .OrderBy(s => chart.Notes[s.NoteId].Time).ToArray();
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(12, taps.Length);
        Assert.Equal(3, slides.Length);
        foreach (var (group, slide) in taps.Chunk(4).Zip(slides))
        {
            Assert.Equal(hand, group[0].Hand);
            Assert.Equal(hand, group[2].Hand);
            Assert.Equal(hand, slide.Hand);
            Assert.NotEqual(hand, group[1].Hand);
            Assert.Equal(group[1].Hand, group[3].Hand);
            Assert.True(group[0].End < group[2].Start && group[2].End < slide.Start);
            Assert.Empty(plan.Replay.PoseAt(hand, group[2].End)!.Contacts);
        }
    }

    [Theory]
    [InlineData("1$-5[8:1],7,1,7,1$-4[8:1],8,1,6")]
    [InlineData("1$-5[8:1],7,1,7,,,1$-4[8:1],8,1,8")]
    public void DifferentAccompanimentOrPauseDoesNotLinkTheGroups(string keys)
    {
        var chart = SimaiParser.ParseChart($"(260){{8}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.Same(plan, SlideExchange.KeepRepeatedStarts(plan, _model, default));
    }

    [Theory]
    [InlineData("(120){#0.022}4x$>5[0.68##7],{#8.4}5x$<4[0.68##7],4,E", true)]
    [InlineData("(120)5<4[0.5##0.48]/4>5[0.5##0.48],E", false)]
    public void PlannerRequiresTimeForALiftAndReturn(string source, bool exchange)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1));
        Assert.True(plan.IsSolved);
        Assert.Equal(exchange, plan.Diagnostics!.TechniqueUsage.ContainsKey("slide-exchange"));
        Assert.Equal(exchange ? 4 : 2, plan.Strokes.Count(s => s.Technique == HandTechnique.Slide));
        if (exchange) Assert.Equal(0, plan.Diagnostics.Movement.ProjectedCrossingSeconds);
    }

    [Fact]
    public void OpposingArcsTradeTailsWithBothHandsOffTheScreen()
    {
        var before = OpposingArcs();
        var plan = SlideExchange.Improve(before, _model, default);
        Assert.True(plan.IsSolved);
        Assert.Equal(before.DXScore, plan.DXScore);
        Assert.Equal(before.Achievement, plan.Achievement);
        Assert.True(plan.Diagnostics!.Movement.ProjectedCrossingSeconds < before.Diagnostics!.Movement.ProjectedCrossingSeconds);
        Assert.Equal(2, plan.Diagnostics.TechniqueUsage["slide-exchange"]);
        foreach (var original in before.Strokes)
        {
            var parts = plan.Strokes.Where(s => s.NoteId == original.NoteId).ToArray();
            Assert.Equal(2, parts.Length);
            Assert.Equal(original.Start, parts[0].Start);
            Assert.Equal(original.Hand, parts[0].Hand);
            Assert.NotEqual(original.Hand, parts[1].Hand);
            Assert.Equal(original.End, parts[1].End);
            Assert.True(parts[0].End < parts[1].Start);
            foreach (var hand in plan.Replay.Hands)
            {
                Assert.Empty(plan.Replay.PoseAt(hand, parts[0].End)!.Contacts);
                Assert.Empty(plan.Replay.PoseAt(hand, (parts[0].End + parts[1].Start) / 2)!.Contacts);
                Assert.NotEmpty(plan.Replay.PoseAt(hand, parts[1].Start)!.Contacts);
            }
        }
        Assert.Same(plan, SlideExchange.Improve(plan, _model, default));
    }

    [Fact]
    public void NoSharedIdleIntervalKeepsOriginalTrajectories()
    {
        var before = OpposingArcs(idle: false);
        Assert.Same(before, SlideExchange.Improve(before, _model, default));
    }

    [Fact]
    public void NextApproachFromTheExchangedExitMustRespectTheSpeedLimit()
    {
        var before = OpposingArcs();
        // 原手在轨尾原地再次落掌。若从另一轨的出口出发，留给进场的一个逻辑帧不足以抵达。
        var tracks = before.Tracks.Select(track =>
        {
            var exit = track.Frames[^1];
            var landing = exit with { Time = exit.Time + PlaybackSession.LogicStep, Contacts = track.Frames[0].Contacts };
            return track with { Frames = [.. track.Frames, landing, exit with { Time = landing.Time + .1 }] };
        }).ToArray();
        var constrained = VerifiedPlan(before.Chart, tracks, before.Strokes);
        Assert.Same(constrained, SlideExchange.Improve(constrained, _model, default));
    }

    [Fact]
    public void TouchCoveredByTheOriginalCrossingVetoesAnOtherwiseValidExchange()
    {
        var before = OpposingArcs();
        var exchanged = SlideExchange.Improve(before, _model, default);
        var touch = before.Replay.Events.First(e => e.IsDown && e.Area == "B8");
        var note = new ChartNote { Id = 2, Kind = NoteKind.Touch, Time = touch.Time, TouchArea = touch.Area };
        var chart = before.Chart with { Notes = [.. before.Chart.Notes, note] };
        var withTouch = VerifiedPlan(chart, before.Tracks, before.Strokes);
        var trial = PlanVerification.Replay(chart, exchanged.Replay, default);
        Assert.Contains(trial.Results, e => e.Note.Id == note.Id && e.Grade != AchievementGrade.Perfect);
        Assert.Same(withTouch, SlideExchange.Improve(withTouch, _model, default));
    }

    private HandPlan OpposingArcs(bool idle = true)
    {
        var chart = SimaiParser.ParseChart("(120)5?<4[0.5##7]/4?>5[0.5##7],E", first: 1);
        var strokes = new List<PlannedStroke>();
        var tracks = new List<HandTrack>();
        foreach (var note in chart.Notes)
        {
            var hand = note.StartPosition == 5 ? HandSide.Left : HandSide.Right;
            var bend = new ChartPoint(0, hand == HandSide.Left ? -.2 : .2);
            var motion = Assert.IsType<ContactMotion>(CreateBentSlideMotion(chart, note, ContactProfile.Palm, bend, .8));
            var frames = ContactFrames(motion.Points, motion.Channel, 0);
            strokes.Add(new(note.Id, hand, frames[0].Time, frames[^1].Time, motion.Channel, HandTechnique.Slide));
            tracks.Add(new(hand, idle ? [.. frames, frames[^1] with { Time = frames[^1].Time + .25 }] : frames));
        }
        return VerifiedPlan(chart, tracks, strokes);
    }

    private HandPlan VerifiedPlan(Chart chart, IReadOnlyList<HandTrack> tracks, IReadOnlyList<PlannedStroke> strokes)
    {
        var replay = new HandReplay(tracks);
        var (results, achievement, dxScore) = PlanVerification.Replay(chart, replay, default);
        var plan = new HandPlan(chart, tracks, replay, strokes, results, achievement, dxScore, [])
        {
            Diagnostics = new(_model.Analyze(tracks, strokes), 0, [], new Dictionary<string, int> { ["slide"] = 2 })
        };
        Assert.True(plan.IsSolved);
        return plan;
    }
}
