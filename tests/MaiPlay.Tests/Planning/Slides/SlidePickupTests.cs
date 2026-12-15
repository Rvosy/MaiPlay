using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class SlidePickupTests
{
    private readonly HumanMotionModel _model = new();

    [Theory]
    [InlineData("4/7<4[8:1],{8}7,3,7", 7)]
    [InlineData("5/2>5[8:1],{8}2,6,2", 2)]
    public void RepeatedButtonHandTakesTheSlideAfterLifting(string source, int key)
    {
        var before = InterferingSlide($"(180){{4}}{source},E", key, -.12, .8);
        Assert.Single(before.Errors);
        var plan = SlidePickup.Improve(before, _model, default);
        Assert.True(plan.IsSolved);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        var keys = plan.Strokes.Where(s => s.Channel == InputChannel.Button &&
            plan.Chart.Notes[s.NoteId].StartPosition == key).ToArray();
        Assert.Equal(3, keys.Length);
        Assert.All(keys, s => Assert.Equal(slide.Hand, s.Hand));
        Assert.True(keys[1].End < slide.Start && slide.End < keys[2].Start);
        Assert.Equal(before.Strokes.Where(s => s.Channel == InputChannel.Button),
            plan.Strokes.Where(s => s.Channel == InputChannel.Button));
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics!.TechniqueUsage.Values.Sum());
        Assert.Same(plan, SlidePickup.Improve(plan, _model, default));
    }

    [Fact]
    public void SlideSpanningTwoEarlyButtonsKeepsBothOuterStrikes()
    {
        var before = InterferingSlide("(180){8}5-2[8:1],3,,{16}5,6,2,E", 5, .12, .73);
        Assert.Equal(2, before.Errors.Count);
        var plan = SlidePickup.Improve(before, _model, default);
        Assert.True(plan.IsSolved);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        Assert.Equal(HandSide.Right, slide.Hand);
        Assert.Equal(before.Strokes.Where(s => s.Channel == InputChannel.Button),
            plan.Strokes.Where(s => s.Channel == InputChannel.Button));
        Assert.All(plan.Diagnostics!.Patterns, p => Assert.Equal(p.Detected, p.Solved));
        Assert.Same(before, SlidePickup.Improve(before, new(maxSpeedMillimetersPerSecond: 1500), default));
    }

    private HandPlan InterferingSlide(string source, int repeated, double shift, double radius)
    {
        var chart = SimaiParser.ParseChart(source, first: 1);
        var strokes = new List<PlannedStroke>();
        var frames = new Dictionary<HandSide, List<HandFrame>> { [HandSide.Left] = [], [HandSide.Right] = [] };
        foreach (var note in chart.Notes)
        {
            if (note.Kind == NoteKind.Slide)
            {
                var motion = CreateInsetSlideMotion(chart, note, ContactProfile.Fingertips, radius)!;
                var points = ContactFrames(motion.Points, InputChannel.Touch, shift, motion.Profile);
                frames[HandSide.Right].AddRange(points);
                strokes.Add(new(note.Id, HandSide.Right, points[0].Time, points[^1].Time, InputChannel.Touch, HandTechnique.Slide));
                continue;
            }
            var hand = note.StartPosition == repeated || shift > 0 && note.StartPosition == 6 ? HandSide.Left : HandSide.Right;
            var position = SlidePath.ButtonPosition(note.StartPosition, CabinetGeometry.ButtonRadius);
            var time = note.Time + (shift > 0 ? .0125 : 0);
            frames[hand].Add(new(time, position, Fingers(position, InputChannel.Button)));
            frames[hand].Add(new(time + Pulse, position, []));
            strokes.Add(new(note.Id, hand, time, time + Pulse, InputChannel.Button));
        }
        var tracks = frames.Select(p => new HandTrack(p.Key, p.Value.OrderBy(f => f.Time).ToArray())).ToArray();
        var replay = new HandReplay(tracks);
        var (results, achievement, dx) = PlanVerification.Replay(chart, replay, default);
        return new(chart, tracks, replay, strokes.OrderBy(s => s.Start).ToArray(), results, achievement, dx, [])
        {
            Diagnostics = new(_model.Analyze(tracks, strokes), 0, TechniqueVerification.Patterns(chart, results, default),
                new Dictionary<string, int> { ["free"] = strokes.Count })
        };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(79.11111111109507)]
    public void AdjacentSlideTailFeedbackDoesNotDelayTheInterferingSlidePastItsOwnWindow(double first)
    {
        var chart = SimaiParser.ParseChart("(135){4}7<4[4:1],,2>5[8:1],1>4[8:1],8<5[8:1],,1>4[8:1]/8<5[8:1],E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var interferingSlide = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Slide && n.StartPosition == 2);
        var action = Assert.Single(plan.Strokes, s => s.NoteId == interferingSlide.Id);
        Assert.True(action.Start < interferingSlide.SlideStartTime);
        Assert.Equal(["index", "middle"], plan.Replay.PoseAt(action.Hand, action.Start + .01)!.Contacts.Select(c => c.Id));
    }
}
