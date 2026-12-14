using System.Numerics;
using Avalonia;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class PlayerMotionTests
{
    [Fact]
    public void RepeatedCrossingsProduceIdenticalPosesAcrossIndependentPlans()
    {
        var palm = new HandContact("palm", InputChannel.Touch, default, .19);
        HandTrack Lane(HandSide side, double sign)
        {
            var frames = new List<HandFrame>();
            for (var i = 0; i < 16; i++)
            {
                var point = new ChartPoint((i % 2 == 0 ? .65 : -.65) * sign, .13 * sign);
                var time = 1 + i * .25 + (side == HandSide.Right ? .02 : 0);
                frames.Add(new(time, point, [palm]));
                frames.Add(new(time + .06, point, []));
            }
            return new(side, frames);
        }

        var replay = new HandReplay([Lane(HandSide.Left, -1), Lane(HandSide.Right, 1)]);
        var first = new PlayerMotion(replay);
        var second = new PlayerMotion(replay);
        for (var i = 0; i < 6 * PlaybackSession.LogicHz; i++)
        {
            var time = i * PlaybackSession.LogicStep;
            Assert.Equal(first.At(time), second.At(time));
        }
    }

    [Fact]
    public void BodyTurnsMoreForDenseReachesThanForAQuietHold()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .19);
        var point = new ChartPoint(.72, -.35);
        var hold = new HandTrack(HandSide.Left, [new(1, point, [contact]), new(3, point, [])]);
        var taps = new List<HandFrame>();
        for (var i = 0; i < 24; i++)
        {
            var time = 1 + i / 12d;
            taps.Add(new(time, point, [contact]));
            taps.Add(new(time + .025, point, []));
        }
        var quiet = new PlayerMotion(new HandReplay([hold])).At(2);
        var busy = new PlayerMotion(new HandReplay([new(HandSide.Left, taps)])).At(2);
        Assert.InRange(Math.Abs(quiet.Chest.X), 0, .04f);
        Assert.True(busy.Chest.X > quiet.Chest.X + .1f);
        Assert.True(Math.Abs(busy.Torso.Y) > Math.Abs(quiet.Torso.Y));
        Assert.Equal(quiet.Left.Palm, busy.Left.Palm);
    }

    [Fact]
    public void BothArmsSettleOnTheirOwnSideAfterACrossedFinish()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .19);
        var motion = new PlayerMotion(new HandReplay([
            new(HandSide.Left, [new(1, new(.8, -.5), [contact]), new(2, new(.8, -.5), [])]),
            new(HandSide.Right, [new(1, new(-.8, .5), [contact]), new(2, new(-.8, .5), [])])
        ]));
        var rest = motion.At(0);
        var end = motion.At(4);
        Assert.Equal(rest.Left.Palm.X, end.Left.Palm.X, 5);
        Assert.Equal(rest.Right.Palm.X, end.Right.Palm.X, 5);
        Assert.False(PlayerMotion.Overlap(end));
        Assert.True(motion.At(1.9).Left.Palm.X > motion.At(1.9).Right.Palm.X);
    }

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

    [Theory]
    [InlineData(HandSide.Left)]
    [InlineData(HandSide.Right)]
    public void OuterKeyUnderFingerPadForBothHands(HandSide side)
    {
        var contact = new HandContact("finger", InputChannel.Button, default, .035);
        for (int key = 1; key <= 8; key++)
        {
            var point = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
            var replay = new HandReplay([new(side, [new(1, point, [contact]), new(1.25, point, [])])]);
            var motion = new PlayerMotion(replay);
            var target = SlidePath.ButtonPosition(key, -CabinetModel.ButtonFace.Center.Y);
            foreach (var time in new[] { 1d, 1.15, 1.25 })
            {
                var pose = motion.At(time);
                var arm = side == HandSide.Left ? pose.Left : pose.Right;
                var forearm = Vector3.Normalize(arm.Wrist - arm.Elbow);
                var hand = Vector3.Normalize(arm.Palm - arm.Wrist);
                Assert.True(Vector3.Dot(forearm, hand) >= MathF.Cos(25 * MathF.PI / 180) - 1e-5f);
                var pad = PanelSpace.Local(arm.Palm + arm.FingerDirection * ArmPose.FingerLength);
                pad.Z -= arm.FingerDrop + ArmPose.FingerRadius * PlayerModel.Unit;
                Assert.Equal((float)target.X, pad.X, 5);
                Assert.Equal(-(float)target.Y, pad.Y, 5);
                Assert.Equal(0, pad.Z, 5);
                Assert.True(PanelSpace.Local(arm.Palm).Z > ArmPose.ContactDepth);
                Assert.Equal(PlayerMotion.PalmLength, Vector3.Distance(arm.Wrist, arm.Palm), 5);
                Assert.Equal(point, replay.PoseAt(side, time)!.Position);
            }
        }
    }

    [Fact]
    public void SweepKeepsItsAngleAndReleasesBeforeTouchSlide()
    {
        var key = new HandContact("finger", InputChannel.Button, default, .035);
        var screen = key with { Channel = InputChannel.Touch };
        ChartPoint Button(int button) => SlidePath.ButtonPosition(button, CabinetGeometry.ButtonRadius);
        var slide = SlidePath.ButtonPosition(4);
        var replay = new HandReplay([new(HandSide.Right, [
            new(1, Button(3), [key]), new(1.08, Button(4), [key]), new(1.105, Button(4), []),
            new(1.12, slide, [screen]), new(1.22, default, [])
        ])]);
        var motion = new PlayerMotion(replay);
        foreach (var time in new[] { 1.01, 1.04, 1.07 })
        {
            var arm = motion.At(time).Right;
            var pad = PanelSpace.Local(arm.Palm + arm.FingerDirection * ArmPose.FingerLength);
            var p = replay.PoseAt(HandSide.Right, time)!.Position;
            var scale = CabinetModel.ButtonRadius / CabinetGeometry.ButtonRadius;
            Assert.Equal((float)(scale * p.X), pad.X, 5);
            Assert.Equal((float)(-scale * p.Y), pad.Y, 5);
        }
        foreach (var edge in new[] { 1d, 1.08, 1.105, 1.12, 1.22 })
            Assert.InRange(Vector3.Distance(motion.At(edge - 1e-6).Right.Palm, motion.At(edge + 1e-6).Right.Palm), 0, .0001f);
        foreach (var time in new[] { 1.12, 1.15, 1.2 })
        {
            var point = replay.PoseAt(HandSide.Right, time)!.Position;
            var palm = PanelSpace.Local(motion.At(time).Right.Palm);
            Assert.Equal((float)point.X, palm.X, 5);
            Assert.Equal((float)-point.Y, palm.Y, 5);
            Assert.Equal(ArmPose.ContactDepth, palm.Z, 5);
        }
    }

    [Fact]
    public void ExternalTrackCanChangeChannelWithoutAnEmptyFrame()
    {
        var button = new HandContact("finger", InputChannel.Button, default, .035);
        var touch = button with { Channel = InputChannel.Touch };
        var point = SlidePath.ButtonPosition(5, CabinetGeometry.ButtonRadius);
        var slide = SlidePath.ButtonPosition(5);
        var replay = new HandReplay([new(HandSide.Left, [
            new(1, point, [button]), new(1.05, slide, [touch]), new(1.1, slide, [touch]), new(1.2, point, [button]),
            new(1.3, point, [])
        ])]);
        var motion = new PlayerMotion(replay);
        Assert.Equal(1, motion.At(1.2).Left.Button);
        Assert.Equal(0, motion.At(1.05).Left.Button);
        Assert.Equal((float)slide.X, motion.At(1.08).Left.Palm.X, 5);
        Assert.Equal(1, motion.At(1).Left.Button);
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
    [InlineData(HandSide.Left, 1)]
    [InlineData(HandSide.Right, -1)]
    public void OnlyIdleHandYieldsDuringRiskyCrossing(HandSide idle, int sign)
    {
        var active = idle == HandSide.Left ? HandSide.Right : HandSide.Left;
        var contact = new HandContact("palm", InputChannel.Touch, default, .1);
        ChartPoint crossed = new(sign * .9, 0), held = new(-sign * .6, 0);
        var replay = new HandReplay([
            new(idle, [new(0, crossed, [contact]), new(1, crossed, []),
                new(3, crossed, [contact]), new(4, crossed, [])]),
            new(active, [new(0, held, [contact]), new(4, held, [])])
        ]);
        var motion = new PlayerMotion(replay);
        Vector3 Palm(HandSide hand, double time)
        {
            var pose = motion.At(time);
            return PanelSpace.Local(hand == HandSide.Left ? pose.Left.Palm : pose.Right.Palm);
        }

        var middle = motion.At(2);
        Assert.True(sign * Palm(idle, 2).X < 0);
        Assert.Equal(crossed, replay.PoseAt(idle, 2)!.Position);
        foreach (var time in new[] { 0d, 1, 1.25, 2, 2.75, 3, 3.5 })
        {
            Assert.Equal((float)held.X, Palm(active, time).X, 5);
            Assert.Equal(ArmPose.ContactDepth, Palm(active, time).Z, 5);
            if (time <= 1 || time >= 3)
            {
                Assert.Equal((float)crossed.X, Palm(idle, time).X, 5);
                Assert.Equal(ArmPose.ContactDepth, Palm(idle, time).Z, 5);
            }
        }
        Assert.Equal(middle, motion.At(2));
    }

    [Fact]
    public void SeparateIdleHandsKeepTheRecordedPath()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .1);
        HandTrack Track(HandSide hand, int sign) => new(hand, [
            new(0, new(sign, 0), [contact]), new(1, new(sign, 0), []),
            new(2, new(sign * .6, .2), []), new(3, new(sign, 0), [contact]), new(4, new(sign, 0), [])]);
        var replay = new HandReplay([Track(HandSide.Left, -1), Track(HandSide.Right, 1)]);
        var motion = new PlayerMotion(replay);
        foreach (var time in new[] { 1.1, 1.5, 2, 2.25, 2.9 })
        {
            var pose = motion.At(time);
            Assert.Equal((float)replay.PoseAt(HandSide.Left, time)!.Position.X, pose.Left.Palm.X, 5);
            Assert.Equal((float)replay.PoseAt(HandSide.Right, time)!.Position.X, pose.Right.Palm.X, 5);
        }
    }

    [Theory]
    [InlineData(HandSide.Left, 2, 1)]
    [InlineData(HandSide.Right, 7, -1)]
    public void ReachingAcrossTurnsChestAndHipsTowardTheButton(HandSide hand, int key, int direction)
    {
        var contact = new HandContact("finger", InputChannel.Button, default, .035);
        var p = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
        var motion = new PlayerMotion(new HandReplay([new(hand, [new(1, p, [contact]), new(2, p, [])])]));
        var pose = motion.At(1.5);
        Assert.True(direction * pose.Hip.X > 0);
        Assert.True(direction * pose.Chest.X > direction * pose.Hip.X);
        var chest = Vector3.Transform(-Vector3.UnitZ, pose.Torso);
        var hips = Vector3.Transform(-Vector3.UnitZ, pose.Pelvis);
        Assert.True(direction * hips.X > 0);
        Assert.True(direction * chest.X > direction * hips.X);
        var arm = hand == HandSide.Left ? pose.Left : pose.Right;
        Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Shoulder, arm.Elbow), 4);
        Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Elbow, arm.Wrist), 4);
        var rest = PlayerModel.Rest(pose, 1);
        Assert.Equal(Quaternion.Identity, rest.Torso);
        Assert.Equal(Quaternion.Identity, rest.Pelvis);
    }

    [Fact]
    public void PalmOpensBeforeTheEdgeLandsAndKeepsItsAxisAsTheOtherEdgeJoins()
    {
        var edge = new HandContact("palm1", InputChannel.Touch, new(-.19, 0), .19) { RigidGroup = "palm" };
        var center = edge with { Id = "palm", Offset = default };
        var other = edge with { Id = "palm2", Offset = new(.19, 0) };
        var p = new ChartPoint(.42, -.3);
        var replay = new HandReplay([new(HandSide.Right, [
            new(1, p, [edge]), new(1.025, p, [center, other, edge]), new(1.05, p, [])])]);
        var motion = new PlayerMotion(replay);
        Assert.InRange(motion.At(.95).Right.PalmAxis.Length(), .01f, .99f);
        var first = motion.At(1).Right.PalmAxis;
        Assert.Equal(1, Math.Abs(first.X), 5);
        foreach (var time in new[] { 1d, 1.0125, 1.025, 1.05 })
        {
            var arm = motion.At(time).Right;
            Assert.Equal(1, Vector3.Dot(first, arm.PalmAxis), 5);
            var palm = PanelSpace.Local(arm.Palm);
            Assert.Equal((float)p.X, palm.X, 5);
            Assert.Equal((float)-p.Y, palm.Y, 5);
            Assert.Equal(ArmPose.ContactDepth, palm.Z, 5);
        }
        Assert.Equal(Vector3.Zero, motion.At(1.2).Right.PalmAxis);
        Assert.Single(replay.PoseAt(HandSide.Right, 1)!.Contacts);
        Assert.Empty(replay.PoseAt(HandSide.Right, 1.05)!.Contacts);
    }

    [Theory]
    [InlineData(2, 7)]
    [InlineData(3, 6)]
    public void CrossedButtonHoldsSeparateForearmsWithoutMovingFingerPads(int leftKey, int rightKey)
    {
        var contact = new HandContact("finger", InputChannel.Button, default, .035);
        HandTrack Hold(HandSide hand, int key)
        {
            var p = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
            return new(hand, [new(1, p, [contact]), new(2, p, [])]);
        }
        var motion = new PlayerMotion(new HandReplay([Hold(HandSide.Left, leftKey), Hold(HandSide.Right, rightKey)]));
        var middle = motion.At(1.5);
        Assert.True(middle.HeadRetraction > 0);
        Assert.Equal(0, PlayerModel.Rest(middle, 1).HeadRetraction);
        foreach (var time in new[] { 1d, 1.25, 1.5, 1.75, 2 })
        {
            var pose = motion.At(time);
            Assert.True(pose.Left.Wrist.X > pose.Right.Wrist.X);
            Assert.False(PlayerMotion.Overlap(pose));
            foreach (var (key, arm) in new[] { (leftKey, pose.Left), (rightKey, pose.Right) })
            {
                var pad = PanelSpace.Local(arm.Palm + arm.FingerDirection * ArmPose.FingerLength);
                var target = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonFaceRadius);
                Assert.Equal((float)target.X, pad.X, 5);
                Assert.Equal(-(float)target.Y, pad.Y, 5);
                Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Shoulder, arm.Elbow), 4);
                Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(arm.Elbow, arm.Wrist), 4);
            }
        }
        Assert.Equal(middle, motion.At(1.5));
    }

    [Theory]
    [InlineData(.3)]
    [InlineData(-.3)]
    public void ShortCrossedGapGoesAroundHeldPalmAndReturnsOnTime(double y)
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .1);
        ChartPoint left = new(.8, 0), right = new(-.8, y);
        var replay = new HandReplay([
            new(HandSide.Left, [new(0, left, [contact]), new(1, left, []),
                new(1.3, left, [contact]), new(2, left, [])]),
            new(HandSide.Right, [new(0, right, [contact]), new(2, right, [])])
        ]);
        var motion = new PlayerMotion(replay);
        foreach (var time in new[] { 1d, 1.1, 1.15, 1.2, 1.3 })
        {
            var pose = motion.At(time);
            var idle = PanelSpace.Local(pose.Left.Palm);
            var held = PanelSpace.Local(pose.Right.Palm);
            Assert.Equal((float)right.X, held.X, 5);
            Assert.Equal(-(float)y, held.Y, 5);
            Assert.Equal(ArmPose.ContactDepth, held.Z, 5);
            Assert.Equal(left, replay.PoseAt(HandSide.Left, time)!.Position);
            if (time == 1 || time == 1.3)
            {
                Assert.Equal((float)left.X, idle.X, 5);
                Assert.Equal(0, idle.Y, 5);
                Assert.Equal(ArmPose.ContactDepth, idle.Z, 5);
            }
            else
            {
                Assert.True(idle.Y * held.Y < 0);
                Assert.False(PlayerMotion.Overlap(pose));
            }
        }
    }

    [Fact]
    public void SaturatedTransitionLeavesNoSpeedForAdditionalRetreat()
    {
        var contact = new HandContact("palm", InputChannel.Touch, default, .1);
        ChartPoint crossed = new(.9375, 0), held = new(-.6, 0);
        // 1/32 秒移动 0.9375，已用完每秒 30 个判定半径的平面速度。
        var motion = new PlayerMotion(new HandReplay([
            new(HandSide.Left, [new(0, default, [contact]), new(1, default, []),
                new(1 + 1d / 32, crossed, []), new(3, crossed, [contact]), new(4, crossed, [])]),
            new(HandSide.Right, [new(0, held, [contact]), new(4, held, [])])
        ]));

        Assert.Equal((float)crossed.X, motion.At(2).Left.Palm.X, 5);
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
