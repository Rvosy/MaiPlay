using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class RigidContactMotionTests
{
    [Fact]
    public void FourFingersKeepTheirIdentityAndSpacingWhenCrossingTheCentre()
    {
        var frames = ContactFrames([
            new(1, new(.8, 0)), new(1.4, new(.01, 0)), new(1.5, new(0, 0)),
            new(1.6, new(-.01, 0)), new(2, new(-.8, 0)), new(2.1, new(-.8, 0))
        ], InputChannel.Touch, 0, ContactProfile.Fingertips);
        var replay = new HandReplay([new(HandSide.Left, frames)]);
        var reference = frames[0].Contacts;
        foreach (var time in new[] { 1.0, 1.45, 1.5, 1.55, 1.9, 2.0 })
        {
            var pose = replay.PoseAt(HandSide.Left, time)!;
            Assert.Equal(4, pose.Contacts.Count);
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal(reference[i].Id, pose.Contacts[i].Id);
                Assert.InRange(reference[i].Offset.DistanceTo(pose.Contacts[i].Offset), 0, 1e-10);
            }
            Assert.Equal(.15, pose.Contacts[0].Offset.DistanceTo(pose.Contacts[^1].Offset), 10);
        }
    }

    [Fact]
    public void HalfTurnPreservesRigidFingerSpacingAndUsesDisplayedGeometryForInput()
    {
        var position = new ChartPoint(.5, .1);
        var replay = new HandReplay([new(HandSide.Right, [
            new(1, position, Fingers(new(0, -1), InputChannel.Touch)),
            new(2, position, Fingers(new(0, 1), InputChannel.Touch)),
            new(2.1, position, [])
        ])]);
        foreach (var time in new[] { 1.25, 1.5, 1.75 })
        {
            var pose = replay.PoseAt(HandSide.Right, time)!;
            Assert.Equal(.15, pose.Contacts[0].Offset.DistanceTo(pose.Contacts[3].Offset), 10);
            Assert.Equal(.05, pose.Contacts[1].Offset.DistanceTo(pose.Contacts[2].Offset), 10);
            foreach (var part in pose.Contacts)
            {
                var expected = ContactMapper.AreasAt(part.Channel,
                    new(position.X + part.Offset.X, position.Y + part.Offset.Y), part.Radius).Order().ToArray();
                var actual = replay.Events.Where(e => e.Time <= time && e.Source == $"hand/Right/{part.Id}")
                    .GroupBy(e => e.Area).Where(g => g.Last().IsDown).Select(g => g.Key).Order().ToArray();
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void RigidContactGroupsSurviveInputLogRoundTrip()
    {
        var position = new ChartPoint(.5, .1);
        var tracks = new HandTrack[] { new(HandSide.Right, [
            new(1, position, Fingers(new(0, -1), InputChannel.Touch)),
            new(2, position, Fingers(new(0, 1), InputChannel.Touch)),
            new(2.1, position, [])
        ]) };
        var expected = new HandReplay(tracks);
        var actual = TestFiles.RoundTrip(new InputLog { Hands = tracks }).HandReplay!;
        Assert.Equal(expected.Events, actual.Events);
        Assert.Equal(expected.PoseAt(HandSide.Right, 1.5)!.Contacts, actual.PoseAt(HandSide.Right, 1.5)!.Contacts);
    }
}
