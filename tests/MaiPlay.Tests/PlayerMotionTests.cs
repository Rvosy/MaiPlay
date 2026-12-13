using System.Numerics;
using Avalonia;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class PlayerMotionTests
{
    [Fact]
    public void WristsFollowForearmsAndFingersSettleAgainstThePanel()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .1);
        HandTrack Track(HandSide side, ChartPoint point) => new(side, [
            new(1, point, [contact]), new(1.2, point, [])]);
        for (int i = 0; i < 16; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI / 8);
            var motion = new PlayerMotion(new HandReplay([
                Track(HandSide.Left, new(-1.14 * cos, 1.14 * sin)),
                Track(HandSide.Right, new(1.14 * cos, 1.14 * sin))]));
            foreach (double time in new[] { 0, .9, 1.05, 1.25, 1.4 })
            {
                var pose = motion.At(time);
                foreach (var arm in new[] { pose.Left, pose.Right })
                {
                    var forearm = Vector3.Normalize(arm.Wrist - arm.Elbow);
                    var hand = arm.Palm - arm.Wrist;
                    Assert.Equal(PlayerMotion.PalmLength, hand.Length(), 5);
                    Assert.True(Vector3.Dot(forearm, Vector3.Normalize(hand)) > MathF.Cos(MathF.PI / 4));
                    Assert.True(PanelSpace.Local(arm.Wrist).Z > PanelSpace.Local(arm.Palm).Z);
                    Assert.True(arm.FingerDirection.Y > 0);
                    var tilt = Vector3.Dot(arm.FingerDirection, PanelSpace.Normal);
                    if (time == 1.05) Assert.Equal(0, tilt, 5);
                    else Assert.True(tilt < 0);
                }
            }
        }
    }

    private static HandReplay Replay() => new([
        new(HandSide.Left, [
            new(1, new(-.75, .54), [new("palm", InputChannel.Touch, default, .1)]),
            new(1.45, new(.91, -.34), [new("palm", InputChannel.Touch, default, .1)]),
            new(1.5, new(.91, -.34), []),
            new(2, new(-.2, 0), [new("palm", InputChannel.Touch, default, .1)]),
            new(2.2, new(-.2, 0), [])
        ])
    ]);

    [Fact]
    public void ContactAndLiftFollowReplayEvenAfterBackwardSeek()
    {
        var replay = Replay();
        var motion = new PlayerMotion(replay);
        var crossed = motion.At(1.45);
        Assert.True(crossed.Left.Palm.X > crossed.Right.Palm.X);
        Assert.Equal(.085f, PanelSpace.Local(crossed.Left.Palm).Z, 5);
        Assert.True(PanelSpace.Local(motion.At(1.65).Left.Palm).Z > .085f);
        Assert.Equal(.085f, PanelSpace.Local(motion.At(2).Left.Palm).Z, 5);
        Assert.Equal(motion.At(-1).Right.Palm, motion.At(3).Right.Palm);
        Assert.Equal(crossed, motion.At(1.45));
        for (var i = 100; i < 240; i++)
        {
            var time = i / 100d;
            var expected = replay.PoseAt(HandSide.Left, time)!.Position;
            var arm = motion.At(time).Left;
            Assert.Equal((float)expected.X, arm.Palm.X, 5);
            Assert.Equal(-(float)expected.Y, PanelSpace.Local(arm.Palm).Y, 5);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Shoulder, arm.Elbow), 4);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Wrist, arm.Elbow), 4);
        }
    }

    [Theory]
    [InlineData(-1.1f, .3f, .46f)]
    [InlineData(0, 0, 1)]
    [InlineData(.82f, .32f, 1)]
    public void ChartAndContactUseTheSameProjection(float yaw, float pitch, float zoom)
    {
        var camera = new SceneCamera(new Size(850, 500), yaw, pitch, zoom);
        var palm = new PlayerMotion(Replay()).At(1.45).Left.Palm;
        var contact = camera.Project(palm - .085f * PanelSpace.Normal);
        var chart = (Matrix.CreateScale(1 / 4.8, 1 / 4.8) * camera.Panel()).Transform(new Point(.91 * 4.8, -.34 * 4.8));
        Assert.InRange(Math.Abs(chart.X - contact.X), 0, .001);
        Assert.InRange(Math.Abs(chart.Y - contact.Y), 0, .001);
    }
}
