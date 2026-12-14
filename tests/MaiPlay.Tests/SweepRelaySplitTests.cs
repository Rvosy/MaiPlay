using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepRelaySplitTests
{
    [Theory]
    [InlineData("7/5,6,5,6/4,5,4,3/5,4,3,2/6,5,4,3/7", 1, HandSide.Right)]
    [InlineData("2/4,3,4,3/5,4,5,6/4,5,6,7/3,4,5,6/2", 1, HandSide.Left)]
    [InlineData("1/8,2,3,2/4,3,4,3/5,4,5,4/6,5,6,2/7", 2, HandSide.Left)]
    [InlineData("8/1,7,6,7/5,6,5,6/4,5,4,5/3,4,3,7/2", 2, HandSide.Right)]
    [InlineData("3/8,2,1,2/8,1,8,7h[#1]/1", 2, HandSide.Left)]
    [InlineData("6/1,7,8,7/1,8,1,2h[#1]/8", 2, HandSide.Right)]
    [InlineData("4/2,3,4,3/5,4,5,4/6,5,6,5/7,6,7,6/8,7,8,7/1,8,1,2h[#0.25]/6,,,8h[#0.25]", 1, HandSide.Right)]
    [InlineData("5/7,6,5,6/4,5,4,5/3,4,3,4/2,3,2,3/1,2,1,2/8,1,8,7h[#0.25]/3,,,1h[#0.25]", 1, HandSide.Left)]
    public void SplitOnlyTheCrossingTailAndKeepBothHandsOnTheirOwnSideAtTheEnd(
        string keys, int splitCount, HandSide finish)
    {
        var chart = SimaiParser.ParseChart($"(162){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var relay = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)),
            s => s.Kind == PatternKind.SweepRelay);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        var steps = relay.Demands.Select(d => strokes[d.Note.Id]).ToArray();
        var groups = (steps.Length - 2) / 4;
        Assert.Equal(3 * groups - splitCount, steps.Count(s => s.SweepFromNoteId.HasValue));
        for (var i = steps.Length - 1 - 4 * splitCount; i < steps.Length - 1; i += 4)
        {
            Assert.NotEqual(finish, steps[i].Hand);
            Assert.Equal(steps[i].NoteId, steps[i + 1].SweepFromNoteId);
            Assert.Equal(finish, steps[i + 2].Hand);
            Assert.Null(steps[i + 2].SweepFromNoteId);
            Assert.Equal(steps[i + 2].NoteId, steps[i + 3].SweepFromNoteId);
        }
        Assert.Equal(finish, steps[^2].Hand);
        Assert.NotEqual(finish, steps[^1].Hand);
        Assert.All(plan.Strokes.Where(s => chart.Notes[s.NoteId].Time > relay.Demands[^1].Start &&
            chart.Notes[s.NoteId].Kind == NoteKind.Hold), s => Assert.NotEqual(finish, s.Hand));
    }
}
