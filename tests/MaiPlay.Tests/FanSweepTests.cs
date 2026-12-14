using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class FanSweepTests
{
    [Theory]
    [InlineData("8b-2[8:1]*-3[8:1],8b", HandSide.Left)]
    [InlineData("1b-7[8:1]*-6[8:1],1b", HandSide.Right)]
    [InlineData("5b-2[8:1]*-3[8:1],5b", HandSide.Left)]
    public void GuardKeepsTheRepeatedButtonWhileOnePalmClearsBothAdjacentTails(string notes, HandSide guard)
    {
        var chart = SimaiParser.ParseChart($"(185){{4}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        Assert.NotEqual(guard, slide.Hand);
        var repeat = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Time == chart.Notes[^1].Time);
        Assert.Equal(guard, repeat.Hand);
        var other = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Slide && n.Id != slide.NoteId);
        var cover = Assert.Single(plan.Diagnostics.CoveredDemands, c => c.DemandId == other.Id);
        Assert.Equal(slide.NoteId, Assert.Single(cover.ActionDemandIds));
        var solo = new HandReplay([plan.Replay.TrackFor(slide.Hand)!]);
        var results = PlanVerification.Replay(chart, solo, default).Results;
        Assert.All(results.Where(e => e.Note.Kind == NoteKind.Slide), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void ConsecutiveRaysCanCoverEachMatchingHeadAtEntry(int key)
    {
        int Key(int step) => (key + step + 7) % 8 + 1;
        var rays = new[] { 2, -2, 3, -3, 4 }.Select(step => $"{key}-{Key(step)}[8:1]");
        var chart = SimaiParser.ParseChart($"(225){{8}}{string.Join(',', rays)},{key},{key},{Key(-2)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(5, slides.Length);
        foreach (var (a, b) in slides.Zip(slides.Skip(1))) Assert.NotEqual(a.Hand, b.Hand);
        foreach (var slide in slides)
        {
            var tap = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Tap &&
                Math.Abs(n.Time - chart.Notes[slide.NoteId].SlideStartTime) < 1e-7);
            var cover = Assert.Single(plan.Diagnostics!.CoveredDemands, c => c.DemandId == tap.Id);
            Assert.Equal(slide.NoteId, Assert.Single(cover.ActionDemandIds));
        }
    }

    [Theory]
    [InlineData(1, 2, 120)]
    [InlineData(2, 2, 240)]
    [InlineData(3, -2, 160)]
    [InlineData(4, 2, 300)]
    [InlineData(5, -2, 199)]
    [InlineData(6, -2, 90)]
    [InlineData(7, -2, 260)]
    [InlineData(8, 2, 220)]
    public void RepeatedOuterButtonKeepsItsHandAndOneContinuousPalmClearsBothSlides(int key, int side, int bpm)
    {
        var before = RepeatedButton(key, side, bpm);
        Assert.True(before.IsExecutable);
        Assert.NotEmpty(PlannerTimingFeedback.EarlyButtonContacts(before));
        Assert.All(before.Errors, e => Assert.Equal(NoteKind.Tap, e.Note.Kind));

        var plan = FanSweep.Improve(before, _model, default);
        Assert.True(plan.IsSolved);
        Assert.All(plan.Diagnostics!.Patterns, p => Assert.Equal(p.Detected, p.Solved));
        Assert.Equal(2, plan.Diagnostics.TechniqueUsage["fan-sweep"]);
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics.TechniqueUsage.Values.Sum());
        Assert.DoesNotContain(plan.Replay.Events, e => e.Channel == InputChannel.Touch && e.Area == $"A{key}");

        var buttons = plan.Strokes.Where(s => s.Channel == InputChannel.Button).ToArray();
        Assert.Equal(6, buttons.Length);
        var guard = Assert.Single(buttons.Select(s => s.Hand).Distinct());
        Assert.Same(before.Replay.TrackFor(guard), plan.Replay.TrackFor(guard));
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Equal(slides[0].End, slides[1].Start);
        Assert.Equal(slides[0].Hand, slides[1].Hand);
        Assert.NotEqual(guard, slides[0].Hand);
        var moving = plan.Replay.TrackFor(slides[0].Hand)!;
        var contact = Assert.Single(moving.Frames, f => f.Contacts.Count != 0);
        Assert.Equal(Contacts(default, InputChannel.Touch, ContactProfile.Palm), contact.Contacts);
        var solo = PlanVerification.Replay(plan.Chart, new HandReplay([moving]), default);
        Assert.All(solo.Results.Where(e => e.Note.Kind == NoteKind.Slide), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        Assert.Same(plan, FanSweep.Improve(plan, _model, default));
    }

    [Fact]
    public void CriticalPalmContactCanStillStealTheFollowingRestrike()
    {
        var plan = HumanPlanner.Plan(RepeatedButton(8, 2, 220).Chart);
        Assert.True(plan.IsSolved);
        Assert.Equal(6, plan.Strokes.Count(s => s.Channel == InputChannel.Button));
        Assert.DoesNotContain(plan.Replay.Events, e => e.IsDown && e.Area == "A8");
    }

    [Fact]
    public void ARecoveredTailClearsItsGapAndAddsOnlyTheMissingAction()
    {
        var before = RepeatedButton(5, -2, 199, missSecond: true);
        var missing = Assert.Single(before.Gaps);
        var after = FanSweep.Improve(before, _model, default);
        Assert.True(after.IsSolved);
        Assert.Equal(before.Strokes.Count + 1, after.Strokes.Count);
        Assert.Contains(after.Strokes, s => s.NoteId == missing.NoteId);
        Assert.Equal(after.Strokes.Count, after.Diagnostics!.TechniqueUsage.Values.Sum());
    }

    [Fact]
    public void RejectsSweepWhenAnotherTouchDependsOnTheOriginalRoute()
    {
        var before = RepeatedButton(5, -2, 199, extraTouch: true);
        var touch = Assert.Single(before.Results, e => e.Note.Kind == NoteKind.Touch);
        Assert.Equal(AchievementGrade.Perfect, touch.Grade);
        Assert.Same(before, FanSweep.Improve(before, _model, default));
    }

    [Fact]
    public void RejectsSweepWhenTravelExceedsTheConfiguredSpeedLimit()
    {
        var before = RepeatedButton(5, -2, 199);
        var slow = new HumanMotionModel(maxSpeedMillimetersPerSecond: 1500);
        Assert.Same(before, FanSweep.Improve(before, slow, default));
    }

    private readonly HumanMotionModel _model = new();

    private HandPlan RepeatedButton(int key, int side, int bpm, bool missSecond = false, bool extraTouch = false)
    {
        int Wrap(int value) => (value + 7) % 8 + 1;
        var step = 30d / bpm;
        var timing = FormattableString.Invariant($"[{3 * step:R}##{.75 * step:R}]");
        var touch = extraTouch ? $"/D{key}" : "";
        var text = $"({bpm}){{8}}{key}-{Wrap(key + side)}{timing},{key}-{Wrap(key - side)}{timing}," +
            $"{key},{key},{key}{touch},{key},E";
        var chart = SimaiParser.ParseChart(text, first: 1.003);
        var button = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
        var guard = button.X < 0 ? HandSide.Left : HandSide.Right;
        var free = guard == HandSide.Left ? HandSide.Right : HandSide.Left;
        var taps = new List<HandFrame>();
        var slides = new List<HandFrame>();
        var strokes = new List<PlannedStroke>();
        var gaps = new List<HandPlanGap>();
        foreach (var note in chart.Notes)
        {
            if (note.Kind == NoteKind.Touch) continue;
            if (note.Kind == NoteKind.Tap)
            {
                taps.Add(new(note.Time, button, Fingers(button, InputChannel.Button)));
                taps.Add(new(note.Time + Pulse, button, []));
                strokes.Add(new(note.Id, guard, note.Time, note.Time + Pulse, InputChannel.Button));
                continue;
            }
            if (missSecond && slides.Count > 0)
            {
                gaps.Add(new(note.Id, note.SlideStartTime, note.EndTime, "占手"));
                continue;
            }

            // 两次独立起滑都先碰 A 区，恰好抢在下一次外键复打前。
            var start = note.SlideStartTime + step - .03;
            var end = start + step / 2;
            var head = SlidePath.ButtonPosition(key, .8);
            slides.Add(new(start, head, Fingers(head, InputChannel.Touch)));
            slides.Add(new(end, SlidePath.ButtonPosition(note.EndPosition, .8), []));
            strokes.Add(new(note.Id, free, start, end, InputChannel.Touch, HandTechnique.Slide));
        }
        HandTrack[] tracks = [new(guard, taps), new(free, slides)];
        var replay = new HandReplay(tracks);
        var (results, achievement, dx) = PlanVerification.Replay(chart, replay, default);
        return new(chart, tracks, replay, strokes.OrderBy(s => s.Start).ToArray(), results, achievement, dx, gaps)
        {
            Diagnostics = new(_model.Analyze(tracks, strokes), 0, TechniqueVerification.Patterns(chart, results, default),
                new Dictionary<string, int> { ["free"] = strokes.Count })
        };
    }
}
