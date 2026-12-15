using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class ConvergingSweepTests
{
    [Theory]
    [InlineData("(225){48}1/8,2/7,3/6,{16}4/5,1b/2")]
    [InlineData("(220){48}8/1,2/7,6/3,{16}4/5,7/8b")]
    [InlineData("(240){48}5/4,3/6,7/2,{16}1/8,4b/3")]
    public void BothHandsSweepThenLiftBeforeReturningToTheRepeatedChord(string keys)
    {
        var chart = SimaiParser.ParseChart($"{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 12, VerificationCandidates = 1 });
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
        {
            var lane = plan.Strokes.Where(s => s.Hand == hand).ToArray();
            Assert.Equal(5, lane.Length);
            VerifySweep(plan, lane[..4]);
            Assert.Null(lane[4].SweepFromNoteId);
            Assert.Empty(plan.Replay.PoseAt(hand, (lane[3].End + lane[4].Start) / 2)!.Contacts);
            Assert.All(lane, s => Assert.InRange(Math.Abs(s.Start - chart.Notes[s.NoteId].Time),
                0, HeadJudgements.TapCriticalWindow));
        }
    }

    [Theory]
    [InlineData("1/8", "2x/7x,3x/6x", "4x/5x", "4/6")]
    [InlineData("4/5", "6x/3x,2x/7x", "8x/1x", "1/7")]
    public void FastExPairsCanUseTheEarlyWindowWithoutTakingOverTheSurroundingChords(
        string first, string middle, string last, string after)
    {
        var chart = SimaiParser.ParseChart($"(180){{4}}{first},{{96}}{middle},{{4}}{last},{after},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
        {
            var lane = plan.Strokes.Where(s => s.Hand == hand).ToArray();
            Assert.Equal(5, lane.Length);
            VerifySweep(plan, lane[1..4]);
            Assert.InRange(chart.Notes[lane[1].NoteId].Time - lane[1].Start,
                HeadJudgements.TapCriticalWindow, HeadJudgements.EarlyInputWindow);
            Assert.InRange(lane[3].Start - lane[1].Start, .13, .2);
            Assert.Equal(HandTechnique.Strike, lane[0].Technique);
            Assert.Equal(HandTechnique.Strike, lane[4].Technique);
        }
    }

    private static void VerifySweep(HandPlan plan, PlannedStroke[] strokes)
    {
        Assert.Null(strokes[0].SweepFromNoteId);
        foreach (var (a, b) in strokes.Zip(strokes.Skip(1)))
        {
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            var pose = plan.Replay.PoseAt(a.Hand, (a.Start + b.Start) / 2)!;
            Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Touch);
        }
    }
}
