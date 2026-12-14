using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class HandDetourTests
{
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
}
