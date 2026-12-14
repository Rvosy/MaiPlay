using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SharedCircleTests
{
    [Theory]
    [InlineData("1q3[4:9]/5q7[4:9]")]
    [InlineData("8p6[4:9]/4p2[4:9]")]
    [InlineData("2q4[4:9]/6q8[4:9]")]
    [InlineData("7p5[4:9]/3p1[4:9]")]
    public void OneHandClearsTheSharedArcBeforeBothHandsFinishOnTheirOwnSide(string notes)
    {
        var chart = SimaiParser.ParseChart($"(190){{4}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var starts = plan.Strokes.Where(s => s.Method == "slide-prepare").OrderBy(s => s.End).ToArray();
        var tails = plan.Strokes.Where(s => s.Method == "slide-resume").ToArray();
        Assert.Equal(2, starts.Length);
        Assert.Equal(2, tails.Length);
        Assert.NotEqual(starts[0].Hand, starts[1].Hand);
        var middle = (starts[0].End + starts[1].End) / 2;
        Assert.Empty(plan.Replay.PoseAt(starts[0].Hand, middle)!.Contacts);
        Assert.NotEmpty(plan.Replay.PoseAt(starts[1].Hand, middle)!.Contacts);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(tails.Min(s => s.Start) - PlaybackSession.LogicStep);
        foreach (var tail in tails)
        {
            Assert.InRange(session.SlideTrace.Last(t => t.NoteId == tail.NoteId).RemainingAreas, 1, 2);
            var x = plan.Replay.PoseAt(tail.Hand, tail.End)!.Position.X;
            Assert.True(tail.Hand == HandSide.Left ? x < 0 : x > 0);
        }
    }
}
