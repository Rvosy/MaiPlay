using MaiPlay.Audio;
using MaiPlay.Core;
using MaiPlay.Rendering;
using NAudio.Wave;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
public sealed class OpeningPracticeTests
{
    [Theory]
    [InlineData(8, 1, -1, .045, 0)]
    [InlineData(5, 4, 1, .06, .012)]
    public void ParallelSweepsOutrankTheSamePathsPlayedInSequence(
        int left, int right, int direction, double interval, double phase)
    {
        var chart = SimaiParser.ParseChart("(120){4}1,2,3,4,E", first: 2);
        HandFrame[] Sweep(int key, int step, double time) => HumanPlanner.ShortSweep(
            Enumerable.Range(0, 3).Select(i => new ChartNote
            {
                Time = time + i * interval, StartPosition = key + step * i
            }).ToArray());
        var replay = new HandReplay([
            new(HandSide.Left, [.. Sweep(left, direction, 2), .. Sweep(left, direction, 5)]),
            new(HandSide.Right, [.. Sweep(right, -direction, 2.32), .. Sweep(right, -direction, 5 + phase)])]);
        var practice = OpeningPractice.Select(chart, replay, 7.5, 8, 1)!;
        Assert.Equal(5, practice.From);
        Assert.Equal(5 + phase + interval * 2 + .025, practice.Until, 7);
        var presses = new ButtonMotion(replay.Events, replay, practice).Presses.Where(p => p.Time < practice.End).ToArray();
        Assert.Equal(6, presses.Length);
        Assert.Equal(4, presses.Count(p => p.Sweep));
    }

    [Theory]
    [InlineData(2, 6)]
    [InlineData(6, 2)]
    public void BurstWinsAgainstEvenlySpacedTapsRegardlessOfSongPosition(double dense, double sparse)
    {
        var chart = SimaiParser.ParseChart("(120){4}1,2,3,4,E", first: 2);
        HandTrack Track(HandSide hand, int key, double phase)
        {
            var point = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
            HandContact[] down = [new("finger", InputChannel.Button, default, .035)];
            var times = new[] { dense, dense + .09, dense + .18, sparse, sparse + .2, sparse + .4 };
            return new(hand, times.Order().SelectMany(t => new HandFrame[]
            {
                new(t + phase, point, down), new(t + phase + .025, point, [])
            }).ToArray());
        }
        var replay = new HandReplay([Track(HandSide.Left, 7, 0), Track(HandSide.Right, 2, .045)]);
        var practice = OpeningPractice.Select(chart, replay, 7.5, 8, 1)!;
        Assert.Equal(dense, practice.From);
        Assert.Equal(dense + .25, practice.Until, 7);
    }

    [Fact]
    public void DenseRunWinsOverRepeatedHoldSamplesAndCannotBeCutOutOfAnOverlappingHold()
    {
        var chart = SimaiParser.ParseChart("(120){4}1h[#1],,,2,3,4,5,6,7,8,E", first: 2);
        var point = SlidePath.ButtonPosition(1, CabinetGeometry.ButtonRadius);
        HandContact[] down = [new("finger", InputChannel.Button, default, .035)];
        var hold = Enumerable.Range(0, 40).Select(i => new HandFrame(2 + i * .01, point, down));
        var right = new HandTrack(HandSide.Right, [
            .. hold, new(2.4, point, []),
            new(7, point, down), new(7.03, point, []),
            new(7.2, point, down), new(7.23, point, []),
            new(7.4, point, down), new(7.43, point, []),
            new(13, point, down), new(13.03, point, []),
            new(13.2, point, down), new(13.23, point, [])]);
        var run = OpeningPractice.Select(chart, new([right]), 7.5, 8)!;
        Assert.Equal(7, run.From);
        Assert.Equal(7.43, run.Until);

        var left = new HandTrack(HandSide.Left, [
            new(6.9, SlidePath.ButtonPosition(8, CabinetGeometry.ButtonRadius), down),
            new(11.1, SlidePath.ButtonPosition(8, CabinetGeometry.ButtonRadius), [])]);
        var alternate = OpeningPractice.Select(chart, new([right, left]), 7.5, 8)!;
        Assert.Equal(13, alternate.From);
        Assert.Equal(13.23, alternate.Until);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(8, false)]
    public void PracticeUsesOriginalHandPosesBeforeAppearanceAndAddsOnlyMissingTime(double first, bool needsPrefix)
    {
        var chart = SimaiParser.ParseChart("(120){4}1/8,2/7,3/6,4/5,3/6,2/7,1/8,2/7,3/6,E", first: first);
        var replay = HumanPlanner.Plan(chart).Replay;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var motion = PlayerMotion.ForReplay(replay);
        var practice = OpeningPractice.Select(chart, replay, 7.75, 8)!;
        Assert.Equal(needsPrefix, practice.Start < 0);
        Assert.InRange(practice.End - practice.Start, 3, 5);
        Assert.True(practice.End <= chart.Notes.Min(n => NoteMotion.AppearTime(n, 7.75, 8)));
        var buttons = new ButtonMotion(replay.Events, replay, practice);
        var original = new ButtonMotion(replay.Events, replay);
        var presses = buttons.Presses.Where(p => p.Time < practice.End).ToList();
        Assert.NotEmpty(presses);
        foreach (var press in presses)
        {
            double t = press.Time + .015;
            Assert.Equal(motion.At(t - practice.Offset), practice.At(t));
            Assert.True(buttons.At(press.Button - 1, t) > .1f);
            Assert.Equal(original.At(press.Button - 1, t - practice.Offset), buttons.At(press.Button - 1, t), 5);
        }
        session.Advance(practice.End);
        Assert.Empty(session.InputHistory);
        Assert.Equal(0, session.Completed);
        Assert.Equal(0, session.DXScore);
        foreach (var t in new[] { practice.Start, practice.End, first, session.FinishTime })
            Assert.Equal(motion.At(t), practice.At(t));
        var middle = (practice.Start + practice.End) / 2;
        session.Seek(middle);
        Assert.Empty(session.InputHistory);
        session.Advance(session.FinishTime);
        Assert.Equal(session.MaximumDXScore, session.DXScore);
    }

    [Fact]
    public void NegativeTimeButtonMixIncludesSweepButNoJudgementOrSeekRetrigger()
    {
        var chart = SimaiParser.ParseChart("(150){16}8,1,2,E", first: .1);
        var replay = new HandReplay([new(HandSide.Right, HumanPlanner.ShortSweep(chart.Notes.ToArray()))]);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var practice = OpeningPractice.Select(chart, replay, 7.5, 8)!;
        var buttons = new ButtonMotion(replay.Events, replay, practice);
        var presses = buttons.Presses.OrderBy(p => p.Time).ToArray();
        Assert.Equal([false, true, true, false, true, true], presses.Select(p => p.Sweep));
        using var bank = new SoundEffects { ButtonVolume = 1 };
        bank.ScheduleReplay(session, presses);
        float[] Read(double origin, bool seeking = false)
        {
            var data = new float[960];
            bank.Mix(new SilenceProvider(SoundEffects.Format).ToSampleProvider(), origin, 1, seeking)
                .Read(data, 0, data.Length);
            return data;
        }
        Assert.True(presses[2].Time < 0);
        Assert.Equal(ButtonStrike.Clips[0][..960], Read(presses[0].Time));
        Assert.Equal(ButtonStrike.Sweeps[1][..960], Read(presses[1].Time));
        Assert.Equal(0, Read(presses[0].Time, true).Max(Math.Abs));
        bank.ButtonVolume = 0;
        Assert.Equal(0, Read(presses[0].Time).Max(Math.Abs));
    }

    [Fact]
    public void EarlyHandTracksAndSlowNotesMoveThePracticeEarlier()
    {
        var chart = SimaiParser.ParseChart("(120){8}1,2,3,E", first: 2);
        var replay = HumanPlanner.Plan(chart).Replay;
        var normal = OpeningPractice.Select(chart, replay, 7.5, 8)!;
        var slow = OpeningPractice.Select(chart, replay, 1, 8)!;
        Assert.True(slow.End < normal.End);
        Assert.Equal(normal.Until - normal.From, slow.Until - slow.From);
        Assert.Null(OpeningPractice.Select(chart, new([]), 7.5, 8));
        var track = replay.TrackFor(replay.Hands[0])!;
        var early = new HandReplay([track with { Frames = [new(.77, default, []), .. track.Frames] }]);
        Assert.Equal(.77 - PlayerMotion.ApproachTime, OpeningPractice.Select(chart, early, 7.5, 8)!.End);
    }
}
