using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanRotationTests
{
    [Theory]
    [InlineData(257, -1, 4)]
    [InlineData(264, 1, 6)]
    [InlineData(280, -1, 8)]
    public void AcceleratingAcrossSeveralLapsKeepsOnlyTheFastFinishOnScreen(int bpm, int direction, int start)
    {
        string Key(int i) => ((start - 1 + i * direction + 64) % 8 + 1).ToString();
        var slow = string.Join(',', Enumerable.Range(0, 8).Select(Key));
        var fast = string.Join(',', Enumerable.Range(8, 17).Select(Key));
        var chart = SimaiParser.ParseChart($"({bpm}){{8}}{slow},{{32}}{fast},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.All(plan.Strokes.Take(8), stroke => Assert.Equal(InputChannel.Button, stroke.Channel));
        VerifyScreenRotation(plan, 8);
    }

    [Theory]
    [InlineData("0.02840909", "1,2,3,4,5,6,7")]
    [InlineData("0.04223", "2,3,4,5,6")]
    [InlineData("0.02840909", "1,2,3,4,5,6,7,8,1")]
    [InlineData("0.0281", "7,6,5,4,3,2,1,8,7")]
    public void QuickArcsAndCirclesUseTheSensorRingWithoutTheButtons(string interval, string keys)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        VerifyScreenRotation(plan, 0);
    }

    [Theory]
    [InlineData(185, InputChannel.Touch)]
    [InlineData(180, InputChannel.Touch)]
    [InlineData(115, InputChannel.Button)]
    public void SweepIntoAChordKeepsItsChannelAcrossTheLastStep(int bpm, InputChannel channel)
    {
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}1,2,3,4,5,6,7,8,1/5,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var lap = plan.Strokes.Where(s => s.NoteId < 9).OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(9, lap.Length);
        Assert.All(lap, stroke => Assert.Equal(channel, stroke.Channel));
        Assert.All(lap.Skip(1), stroke => Assert.Equal(stroke.NoteId - 1, stroke.SweepFromNoteId));
        var partner = plan.Strokes.Single(s => s.NoteId == 9);
        Assert.NotEqual(lap[0].Hand, partner.Hand);
        Assert.Equal(InputChannel.Button, partner.Channel);
    }

    [Fact]
    public void InfeasibleLapsDoNotLinkRepeatedButtonsAcrossAMissedLap()
    {
        // 慢速入场使后段走混合接力。任一手跳过一整圈再落同键，必须先有释放边沿。
        var chart = SimaiParser.ParseChart("(120){#0.115}5,6,7,8,{#0.018}1,2,3,4,5,6,7,8,1,2,3,4,5,6,7,8,1,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.False(plan.IsSolved);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        foreach (var stroke in plan.Strokes)
            if (stroke.SweepFromNoteId is { } previous)
                Assert.NotEqual(chart.Notes[previous].StartPosition, chart.Notes[stroke.NoteId].StartPosition);
    }

    private static void VerifyScreenRotation(HandPlan plan, int start)
    {
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Id} {e.Grade}")));
        Assert.Equal(plan.Chart.Notes.Count, plan.Strokes.Count);
        var rotation = plan.Strokes.Skip(start).ToArray();
        var hand = Assert.Single(rotation.Select(s => s.Hand).Distinct());
        Assert.Null(rotation[0].SweepFromNoteId);
        Assert.All(rotation, s =>
        {
            Assert.Equal(InputChannel.Touch, s.Channel);
            Assert.Equal(HandTechnique.Rotation, s.Technique);
        });
        foreach (var (from, to) in rotation.Zip(rotation.Skip(1))) Assert.Equal(from.NoteId, to.SweepFromNoteId);
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        foreach (var frame in frames.Where(f => f.Time >= rotation[0].Start && f.Time <= rotation[^1].Start))
        {
            Assert.Contains(frame.Contacts, c => c.Channel == InputChannel.Touch);
            Assert.True(frame.Position.DistanceTo(default) < 1);
        }
        Assert.True(new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SatisfiesMotionConstraints);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(plan.Chart.Notes.Count, results.Length);
        Assert.All(results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
    }
}
