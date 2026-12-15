using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HandDetourTests
{
    [Theory]
    [InlineData(HandSide.Left, .22)]
    [InlineData(HandSide.Right, .23)]
    public void AirborneButtonHandPassesBelowTheSlidingArm(HandSide moving, double interval)
    {
        var other = moving == HandSide.Left ? HandSide.Right : HandSide.Left;
        ChartPoint Point(int key, double radius = 1) =>
            SlidePath.ButtonPosition(moving == HandSide.Left ? key : 9 - key, radius);
        // 一手持续划星，另一手在每段起滑后半个点按的时间击打下一颗星头。
        int[] path = [6, 8, 2, 4];
        var taps = new List<HandFrame>();
        var slide = new List<HandFrame>();
        var samples = (int)Math.Ceiling(interval * PlaybackSession.LogicHz);
        for (var i = 0; i < path.Length - 1; i++)
        {
            var time = 1.003 + i * interval;
            var key = Point(path[i + 1], CabinetGeometry.ButtonRadius);
            taps.Add(new(time + .0125, key, ContactTrajectoryCompiler.Fingers(key, InputChannel.Button)));
            taps.Add(new(time + .0375, key, []));
            for (var j = 0; j < samples; j++)
            {
                var u = (double)j / samples;
                var p = ChartPoint.Lerp(Point(path[i]), Point(path[i + 1]), u);
                slide.Add(new(time + interval * u, p, [
                    new("index", InputChannel.Touch, new(-.035, 0), .035) { RigidGroup = "slide-tips" },
                    new("middle", InputChannel.Touch, new(.035, 0), .035) { RigidGroup = "slide-tips" }
                ]));
            }
        }
        slide.Add(new(1.003 + 3 * interval, Point(path[^1]), []));
        HandTrack[] tracks = [new(moving, taps), new(other, slide)];
        var model = new HumanMotionModel();
        var original = new HandPlan(new Chart("", "", "", 5, "", [], 2), tracks, new HandReplay(tracks), [], [], 0, 0, [])
        {
            Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>())
        };
        var plan = HandPreparation.Improve(original, model, default);
        Assert.Equal(original.Replay.Events, plan.Replay.Events);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var before = new PlayerMotion(original.Replay);
        var after = new PlayerMotion(plan.Replay);
        var times = Enumerable.Range(0, samples).Select(i => 1.003 + i * PlaybackSession.LogicStep).ToArray();
        Assert.Contains(times, t => PlayerMotion.Overlap(before.At(t)));
        Assert.DoesNotContain(times, t => PlayerMotion.Overlap(after.At(t)));
    }

    [Fact]
    public void FlightPreservesSlideMomentumAndPreparesTheNextDirectionWithoutChangingInputs()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .19);
        HandTrack[] tracks = [new(HandSide.Right, [
            new(.9, new(.2, -.4), [contact]), new(1, new(.6, -.4), []),
            new(1.2, new(.6, .3), [contact]), new(1.3, new(.2, .3), [])
        ])];
        var model = new HumanMotionModel();
        var original = new HandPlan(new Chart("", "", "", 5, "", [], 1.3), tracks, new HandReplay(tracks), [], [], 0, 0, [])
        {
            Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>())
        };
        var plan = HandPreparation.Improve(original, model, default);
        Assert.Equal(original.Replay.Events, plan.Replay.Events);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var departure = plan.Replay.PoseAt(HandSide.Right, 1.01)!;
        var approach = plan.Replay.PoseAt(HandSide.Right, 1.19)!;
        Assert.Empty(departure.Contacts);
        Assert.Empty(approach.Contacts);
        Assert.True(departure.Position.X > .62 && approach.Position.X > .62);
        Assert.True(departure.Position.Y < -.38 && approach.Position.Y > .28);
        var middle = plan.Replay.PoseAt(HandSide.Right, 1.1)!.Position;
        Assert.InRange(middle.Y, -.07, -.03);
    }

    [Theory]
    [InlineData(HandSide.Right, 1)]
    [InlineData(HandSide.Left, -1)]
    public void CrossBodyReleaseClearsTheNextDiagonalWithoutChangingInputs(HandSide returning, int side)
    {
        // 一掌斜划到对侧后离屏，另一掌随即向反方向斜划。原路回上方会穿过另一条手臂。
        var other = returning == HandSide.Right ? HandSide.Left : HandSide.Right;
        ChartPoint P(double x, double y) => new(side * x, y);
        HandContact palm = new("palm", InputChannel.Touch, default, ContactTrajectoryCompiler.PalmRadius);
        HandTrack[] tracks =
        [
            new(returning, [new(.825, P(.38, -.92), [palm]), new(1, P(-.92, .38), []),
                new(1.075, P(-.92, .38), []), new(1.35, P(-.1, -.92), [palm]), new(1.4, P(-.1, -.92), [])]),
            new(other, [new(1, P(-.38, -.92), [palm]), new(1.175, P(.92, .38), []),
                new(1.3, P(-.55, -.92), [palm]), new(1.325, P(-.55, -.92), [])])
        ];
        var model = new HumanMotionModel();
        var chart = new Chart("", "", "", 5, "", [], 1.4);
        var original = new HandPlan(chart, tracks, new HandReplay(tracks), [], [], 0, 0, [])
        {
            Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>())
        };
        var plan = HandPreparation.Improve(original, model, default);
        var midway = plan.Replay.PoseAt(returning, 1.175)!;
        Assert.Empty(midway.Contacts);
        Assert.True(side * midway.Position.X > 0);
        Assert.Equal(original.Replay.Events, plan.Replay.Events);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var before = new PlayerMotion(original.Replay);
        var after = new PlayerMotion(plan.Replay);
        var times = Enumerable.Range(0, (int)(.35 * PlaybackSession.LogicHz))
            .Select(i => 1 + i * PlaybackSession.LogicStep).ToArray();
        Assert.Contains(times, t => PlayerMotion.Overlap(before.At(t)));
        Assert.DoesNotContain(times, t => PlayerMotion.Overlap(after.At(t)));
    }

    [Theory]
    [InlineData(HandSide.Right, .16)]
    [InlineData(HandSide.Left, .2)]
    public void FreeHandAvoidsStationaryPalmWithoutMovingEitherContact(HandSide moving, double gap)
    {
        ChartPoint Position(int key) => SlidePath.ButtonPosition(moving == HandSide.Right ? key : 9 - key);
        var other = moving == HandSide.Right ? HandSide.Left : HandSide.Right;
        HandContact palm = new("palm", InputChannel.Touch, default, ContactTrajectoryCompiler.PalmRadius);
        HandTrack[] tracks =
        [
            new(moving, [new(.975, Position(1), [palm]), new(1, Position(1), []),
                new(1 + gap, Position(4), [palm]), new(1.05 + gap, Position(4), [])]),
            new(other, [new(.96, Position(3), [palm]), new(1.36, Position(3), [])])
        ];
        var model = new HumanMotionModel();
        var original = new HandPlan(new Chart("", "", "", 5, "", [], 1.4), tracks, new HandReplay(tracks), [], [], 0, 0, [])
        {
            Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>())
        };
        var plan = HandPreparation.ClearReturns(original, model, default);
        Assert.Equal(original.Replay.Events, new HandReplay(plan.Tracks).Events);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var times = Enumerable.Range(0, (int)Math.Ceiling(gap * PlaybackSession.LogicHz))
            .Select(i => 1 + i * PlaybackSession.LogicStep).ToArray();
        var before = new PlayerMotion(original.Replay);
        var after = new PlayerMotion(plan.Replay);
        Assert.Contains(times, t => PlayerMotion.Overlap(before.At(t)));
        Assert.DoesNotContain(times, t => PlayerMotion.Overlap(after.At(t)));
    }
}
