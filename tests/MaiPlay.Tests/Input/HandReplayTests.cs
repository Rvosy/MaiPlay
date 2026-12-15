using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HandReplayTests
{
    private static readonly HandContact Finger = new("fingers", InputChannel.Touch, new(0, 0), .035);
    private static Chart EmptyChart => SimaiParser.ParseChart("(120)E");

    [Fact]
    public void ChangingChannelsReleasesInOldOrderBeforePressingInNewOrder()
    {
        var thumb = Finger with { Id = "thumb" };
        var key = SlidePath.ButtonPosition(3, CabinetGeometry.ButtonRadius);
        var touch = Finger with { Offset = new(-key.X, -key.Y) };
        var replay = new HandReplay([new(HandSide.Left,
        [
            new(0, key, [touch, thumb with { Offset = touch.Offset }]),
            new(1, key, [thumb with { Channel = InputChannel.Button }, Finger with { Channel = InputChannel.Button }]),
            new(2, key, [])
        ])]);
        Assert.Equal(
            [("hand/Left/fingers", false), ("hand/Left/thumb", false), ("hand/Left/thumb", true), ("hand/Left/fingers", true)],
            replay.Events.Where(e => e.Time == 1).Select(e => (e.Source, e.IsDown)));
    }

    [Fact]
    public void SampledInputsMatchContactEventsAcrossSensorAndChannelChanges()
    {
        var key = SlidePath.ButtonPosition(3, CabinetGeometry.ButtonRadius);
        var a = new ChartPoint(-.8, 0);
        var b = new ChartPoint(.8, 0);
        var button = Finger with { Channel = InputChannel.Button };
        var replay = new HandReplay([new(HandSide.Left,
        [
            new(0, a, [Finger]), new(1, b, [Finger]), new(1.5, b, []),
            new(2, key, [button]), new(2.5, key, [button]) { ButtonGlide = true },
            new(3, key, [button]), new(3.5, key, [])
        ])]);
        const string source = "hand/Left/fingers";
        var contacts = new List<ContactEvent>();
        for (var i = 0; i <= PlaybackSession.LogicHz; i++)
        {
            var t = i / (double)PlaybackSession.LogicHz;
            contacts.Add(new(t, source, InputChannel.Touch, ChartPoint.Lerp(a, b, t), Finger.Radius, true));
        }
        contacts.Add(new(1.5, source, InputChannel.Touch, b, Finger.Radius, false));
        foreach (var t in new[] { 2d, 3d })
        {
            contacts.Add(new(t, source, InputChannel.Button, key, button.Radius, true));
            contacts.Add(new(t + .5, source, InputChannel.Button, key, button.Radius, false));
        }
        Assert.Equal(ContactMapper.Convert(contacts), replay.Events);
    }

    [Fact]
    public void LocalChangesMatchFullReplayAcrossOverlappingHoldsAndDelayedEdges()
    {
        var thumb = Finger with { Id = "thumb", DelaySeconds = 2d / 60 };
        var position = SlidePath.ButtonPosition(1, 1.12);
        var key = new HandContact("key", InputChannel.Button, default, .035);
        HandFrame[] frames =
        [
            new(0, default, [thumb]), new(.48, default, []),
            new(.49, position, []), new(.51, position, [key]), new(.55, position, []),
            new(.7, new(.4, .4), [thumb]), new(.8, default, []),
            new(1, position, [key]), new(1.1, position, [])
        ];
        var left = new HandTrack(HandSide.Left, frames);
        var right = new HandTrack(HandSide.Right,
        [
            new(.5, new(-.8, .2), [Finger]), new(.72, new(.8, .2), [Finger]), new(.76, default, [])
        ]);
        var replay = new HandReplay([left, right]);
        Check([.. frames[..3], frames[3] with { Time = .504 }, .. frames[4..]]);
        Check([.. frames[..4], new(.54, new(.7, .7), [thumb]), .. frames[4..]]);
        Check([.. frames[..3], .. frames[5..]]);
        Check(frames[2..]);
        Check(frames[..^2]);
        Check([.. frames]);

        void Check(HandFrame[] edited)
        {
            HandTrack[] tracks = [left with { Frames = edited }, right];
            var updated = new HandReplay(tracks, replay);
            Assert.Equal(new HandReplay(tracks).Events, updated.Events);
            Assert.Equal(replay.Events, new HandReplay([left, right], updated).Events);
        }
    }

    [Fact]
    public void OneHandCanCoverAdjacentSensorsAndBothInputChannels()
    {
        var p = new ChartPoint(-.6010189638431336, -.6010189638431331);
        var button = SlidePath.ButtonPosition(7, 1.12);
        var replay = new HandReplay([new(HandSide.Left,
        [
            new(0, p, []),
            new(1, p, [new("palm", InputChannel.Touch, new(0, 0), .18),
                new("fingers", InputChannel.Button, new(button.X - p.X, button.Y - p.Y), .04)]),
            new(2, p, [])
        ])]);
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(1.1);
        Assert.Single(replay.Hands);
        Assert.Equal(p, replay.PoseAt(HandSide.Left, 1.1)!.Position);
        foreach (var area in new[] { SensorArea.A7, SensorArea.A8, SensorArea.D8, SensorArea.E8 })
        {
            Assert.True(session.Inputs.IsSensorOn(area));
            Assert.All(session.Inputs.SensorSources(area), s => Assert.Equal(HandSide.Left, replay.HandForSource(s)));
        }
        Assert.True(session.Inputs.IsButtonOn(7));
        session.Advance(2.1);
        Assert.False(session.Inputs.IsButtonOn(7));
        Assert.False(session.Inputs.IsSensorOn(SensorArea.A7));
        Assert.Equal(p, replay.PoseAt(HandSide.Left, 2.1)!.Position);
        Assert.Empty(replay.PoseAt(HandSide.Left, 2.1)!.Contacts);
    }

    [Fact]
    public void FinishedHandKeepsItsReleasedPositionWhileTheOtherHandContinues()
    {
        var left = new HandTrack(HandSide.Left,
            [new(1, new(-.8, 0), [Finger]), new(1.1, new(-.8, 0), [])]);
        var right = new HandTrack(HandSide.Right,
            [new(2, new(.8, 0), []), new(3, new(0, 0), [Finger]), new(3.1, new(0, 0), [])]);
        var replay = new HandReplay([left, right]);

        Assert.Null(replay.PoseAt(HandSide.Left, .9));
        foreach (var time in new[] { 1.2, 2.5, 4.0, 10.0 })
        {
            var pose = Assert.IsType<HandPose>(replay.PoseAt(HandSide.Left, time));
            Assert.Equal(left.Frames[^1].Position, pose.Position);
            Assert.Empty(pose.Contacts);
        }
        Assert.Equal(right.Frames[^1].Position, replay.PoseAt(HandSide.Right, 10)!.Position);
        Assert.Empty(replay.PoseAt(HandSide.Right, 10)!.Contacts);
        Assert.Equal(new HandReplay([left]).Events,
            replay.Events.Where(e => replay.HandForSource(e.Source) == HandSide.Left));
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(4);
        Assert.All(Enum.GetValues<SensorArea>(), a => Assert.False(session.Inputs.IsSensorOn(a)));
    }

    [Fact]
    public void LongBreakReturnsToSameSideThenPreparesTheNextPair()
    {
        var chart = SimaiParser.ParseChart("(120){#1}1/8,,,2/7,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        foreach (var hand in plan.Replay.Hands)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == hand).OrderBy(s => s.Start).ToArray();
            Assert.Equal(2, strokes.Length);
            var released = plan.Replay.PoseAt(hand, strokes[0].End)!;
            var waiting = plan.Replay.PoseAt(hand, (strokes[0].End + strokes[1].Start) / 2)!;
            var ready = plan.Replay.PoseAt(hand, strokes[1].Start - .075)!;
            var hit = plan.Replay.PoseAt(hand, strokes[1].Start)!;
            var finished = plan.Replay.PoseAt(hand, strokes[1].End + 1)!;
            Assert.Empty(released.Contacts);
            Assert.Empty(waiting.Contacts);
            Assert.True(waiting.Position.Y > 0 && (hand == HandSide.Left ? waiting.Position.X < 0 : waiting.Position.X > 0));
            Assert.Empty(ready.Contacts);
            Assert.NotEmpty(hit.Contacts);
            Assert.InRange(ready.Position.DistanceTo(hit.Position), 0, 1e-8);
            Assert.Empty(finished.Contacts);
            Assert.InRange(finished.Position.DistanceTo(waiting.Position), 0, 1e-8);
        }
    }

    [Fact]
    public void MediumBreakStartsMovingOnReleaseAndWaitsAboveTheNextButtons()
    {
        var chart = SimaiParser.ParseChart("(120){4}1/8,2/7,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        foreach (var hand in plan.Replay.Hands)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == hand).ToArray();
            var start = plan.Replay.PoseAt(hand, strokes[0].End)!;
            var moving = plan.Replay.PoseAt(hand, strokes[0].End + .1)!;
            var ready = plan.Replay.PoseAt(hand, strokes[1].Start - .1)!;
            var hit = plan.Replay.PoseAt(hand, strokes[1].Start)!;
            Assert.Empty(moving.Contacts);
            Assert.Empty(ready.Contacts);
            Assert.InRange(start.Position.DistanceTo(moving.Position), .05, .8);
            Assert.True(moving.Position.DistanceTo(hit.Position) < start.Position.DistanceTo(hit.Position));
            Assert.InRange(ready.Position.DistanceTo(hit.Position), 0, 1e-8);
        }
        Assert.Equal(plan.Replay.Events, TestFiles.RoundTrip(new InputLog { Hands = plan.Tracks }).Events);
    }

    [Fact]
    public void RapidRestrikesStayAtTheButtonsWithoutDetours()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(180){16}1/8,1/8,1/8,E", first: 1));
        Assert.True(plan.IsSolved);
        foreach (var track in plan.Tracks)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == track.Hand).ToArray();
            var first = plan.Replay.PoseAt(track.Hand, strokes[0].Start)!;
            Assert.All(track.Frames.Where(f => f.Time >= strokes[0].Start && f.Time <= strokes[^1].End),
                f => Assert.Equal(first.Position, f.Position));
        }
    }

    [Fact]
    public void SlowHandsKeepTheirSpeedLimitDuringPreparationAndRecovery()
    {
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: 600, preferredSpeedMillimetersPerSecond: 580);
        var chart = SimaiParser.ParseChart("(120){#0.5}1/8,2/7,E", first: 2);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Assert.True(plan.IsSolved);
        Assert.True(model.Analyze(plan.Tracks).PeakSpeedMillimetersPerSecond <= model.MaxSpeedMillimetersPerSecond);
        Assert.All(plan.Tracks, track => Assert.True(track.Frames[^1].Position.Y > 0));
    }

    [Fact]
    public void StraightApproachCanStartEarlierWithoutFlatteningTheOtherHandsDetour()
    {
        var model = new HumanMotionModel();
        HandTrack[] tracks =
        [
            new(HandSide.Left, [new(1, new(-.8, -.4), [Finger]), new(1.1, new(-.8, -.4), []),
                new(2.8, new(-.8, -.4), []), new(2.9, new(-.8, 0), []),
                new(3, new(-.8, .4), [Finger]), new(3.1, new(-.8, .4), [])]),
            new(HandSide.Right, [new(1, new(.8, -.4), [Finger]), new(1.5, new(.8, 0), []),
                new(2, new(1.1, .2), []), new(3, new(.8, .4), [Finger]), new(3.1, new(.8, .4), [])])
        ];
        var original = new HandPlan(EmptyChart, tracks, new HandReplay(tracks), [], [], 0, 0, [])
        {
            Diagnostics = new(model.Analyze(tracks), 0, [], new Dictionary<string, int>())
        };
        var plan = HandPreparation.Improve(original, model, default);
        Assert.Equal(original.Replay.Events, plan.Replay.Events);
        Assert.True(plan.Replay.PoseAt(HandSide.Left, 2)!.Position.Y > 0);
        Assert.Equal(new ChartPoint(1.1, .2), plan.Replay.PoseAt(HandSide.Right, 2)!.Position);
    }

    [Fact]
    public void LiftedTravelMovesMarkerWithoutActivatingIntermediateRegions()
    {
        var replay = new HandReplay([new(HandSide.Left,
        [
            new(0, new(-.8, 0), [Finger]), new(.1, new(-.8, 0), []),
            new(1.1, new(.8, 0), []), new(1.2, new(.8, 0), [Finger]), new(1.3, new(.8, 0), [])
        ])]);
        var pose = replay.PoseAt(HandSide.Left, .6)!;
        Assert.InRange(pose.Position.DistanceTo(new(0, 0)), 0, 1e-10);
        Assert.Empty(pose.Contacts);
        Assert.DoesNotContain(replay.Events, e => e.Area == "C");
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(.6);
        Assert.All(Enum.GetValues<SensorArea>(), a => Assert.False(session.Inputs.IsSensorOn(a)));
    }

    [Fact]
    public void ContactMovementBetweenKeyframesProducesRealIntermediateInput()
    {
        var replay = new HandReplay([new(HandSide.Right,
        [
            new(0, new(-.8, 0), []), new(1, new(-.8, 0), [Finger]),
            new(2, new(.8, 0), [Finger]), new(2.1, new(.8, 0), [])
        ])]);
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(1.5);
        Assert.True(session.Inputs.IsSensorOn(SensorArea.C));
        Assert.Contains(replay.Events, e => e.Area == "C" && e.IsDown && e.Time > 1 && e.Time < 1.5);
        session.Advance(2.1);
        Assert.False(session.Inputs.IsSensorOn(SensorArea.C));
    }

    [Fact]
    public void InterpolatedContactGeometryAndChannelChangesDriveActualInputs()
    {
        var button = SlidePath.ButtonPosition(1, 1.12);
        var replay = new HandReplay([new(HandSide.Left, [
            new(1, new(-.6, 0), [new("finger", InputChannel.Touch, new(-.2, 0), .01)]),
            new(2, new(.6, 0), [new("finger", InputChannel.Touch, new(.2, 0), .07)]),
            new(3, button, [new("finger", InputChannel.Button, new(0, 0), .035)]),
            new(4, button, [])
        ])]);
        var middle = replay.PoseAt(HandSide.Left, 1.5)!;
        Assert.Equal(new ChartPoint(0, 0), middle.Position);
        var contact = Assert.Single(middle.Contacts);
        Assert.Equal(new ChartPoint(0, 0), contact.Offset);
        Assert.Equal(.04, contact.Radius, 12);
        var beforeChannelChange = Assert.Single(replay.PoseAt(HandSide.Left, 2.5)!.Contacts);
        Assert.Equal(InputChannel.Touch, beforeChannelChange.Channel);
        Assert.Equal(new ChartPoint(.2, 0), beforeChannelChange.Offset);
        Assert.Equal(.07, beforeChannelChange.Radius);
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(1.5);
        Assert.True(session.Inputs.IsSensorOn(SensorArea.C));
        Assert.DoesNotContain(replay.Events, e => e.Channel == InputChannel.Button && e.Time < 3);
        session.Advance(3 + PlaybackSession.LogicStep);
        Assert.True(session.Inputs.IsButtonOn(1));
        Assert.All(Enum.GetValues<SensorArea>(), area => Assert.False(session.Inputs.IsSensorOn(area)));
        session.Advance(4 + PlaybackSession.LogicStep);
        Assert.False(session.Inputs.IsButtonOn(1));
    }

    [Fact]
    public void ShortPulseKeepsItsHandAttributionForTheLatchedSample()
    {
        var replay = new HandReplay([new(HandSide.Left,
        [new(1, new(0, 0), []), new(1.001, new(0, 0), [Finger]), new(1.002, new(0, 0), [])])]);
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(241d / 240);
        Assert.True(session.Inputs.IsSensorOn(SensorArea.C));
        Assert.Equal(HandSide.Left, replay.HandForSource(Assert.Single(session.Inputs.SensorSources(SensorArea.C))));
        session.Advance(242d / 240);
        Assert.False(session.Inputs.IsSensorOn(SensorArea.C));
        Assert.Empty(session.Inputs.SensorSources(SensorArea.C));
    }

    [Fact]
    public void OverlappingPartsAndHandsReleaseIndependentlyAndResetClearsOwnership()
    {
        var replay = new HandReplay([
            new(HandSide.Left, [new(0, new(0, 0), [Finger, Finger with { Id = "thumb" }]),
                new(1, new(0, 0), [Finger]), new(2, new(0, 0), [])]),
            new(HandSide.Right, [new(.5, new(0, 0), [Finger]), new(3, new(0, 0), [])])
        ]);
        var session = new PlaybackSession(EmptyChart, PlayMode.Algorithm, replay.Events);
        session.Advance(1.1);
        Assert.Equal(2, session.Inputs.SensorSources(SensorArea.C).Count);
        session.Advance(2.1);
        Assert.True(session.Inputs.IsSensorOn(SensorArea.C));
        Assert.Equal(HandSide.Right, replay.HandForSource(Assert.Single(session.Inputs.SensorSources(SensorArea.C))));
        session.Reset();
        Assert.Empty(session.Inputs.SensorSources(SensorArea.C));
        Assert.False(session.Inputs.IsSensorOn(SensorArea.C));
    }

    [Fact]
    public void HandsImportReplaysThroughNormalJudgementsAtDifferentUpdateRates()
    {
        var p = SlidePath.ButtonPosition(1, .88);
        var log = TestFiles.RoundTrip(new InputLog { Hands = [new(HandSide.Right,
            [new(0, p, []), new(1, p, [Finger]), new(1.05, p, [])])] });
        Assert.NotNull(log.HandReplay);
        var chart = SimaiParser.ParseChart("(120)1,E", first: 1);
        var bulk = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        var expected = bulk.Advance(3);
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(expected, e => e.IsFinal).Grade);
        foreach (var hz in new[] { 29, 60, 144 })
        {
            var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
            var events = new List<PlaybackEvent>();
            for (var i = 0; i <= 3 * hz; i++) events.AddRange(session.Advance(i / (double)hz));
            Assert.Equal(expected, events);
        }
    }

    [Fact]
    public void ImportRejectsMixedInputsUnreleasedHandsAndUnboundedExpansion()
    {
        var track = new HandTrack(HandSide.Left, [new(0, new(0, 0), []), new(1, new(0, 0), [])]);
        Assert.Throws<InvalidDataException>(() => TestFiles.RoundTrip(new InputLog { Hands = [track],
            Events = [new(0, InputChannel.Button, "1", true)] }));
        Assert.Throws<InvalidDataException>(() => TestFiles.RoundTrip(new InputLog { Hands = [track, track] }));
        Assert.Throws<InvalidDataException>(() => TestFiles.RoundTrip(new InputLog { Hands =
            [track with { Frames = [new(0, new(0, 0), []), new(1, new(0, 0), [Finger])] }] }));
        Assert.Throws<InvalidDataException>(() => TestFiles.RoundTrip(new InputLog { Hands =
            [track with { Frames = [new(0, new(0, 0), []), new(1e8, new(0, 0), [])] }] }));
    }

    [Fact]
    public void IncludedHandReplayCompletesWithRealInput()
    {
        var directory = TestFiles.Sample("HandReplay");
        var chart = SimaiParser.LoadSong(directory).Charts.Single();
        var log = InputLog.Load(Path.Combine(directory, "hands.json"));
        var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        var events = session.Advance(session.FinishTime + .1);
        Assert.Equal(14, session.Completed);
        Assert.Equal(0, session.Missed);
        Assert.All(events.Where(e => e.IsFinal), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        Assert.Empty(session.Inputs.SensorSources(SensorArea.A2));
        Assert.All(Enumerable.Range(1, 8), b => Assert.Empty(session.Inputs.ButtonSources(b)));
    }
}
