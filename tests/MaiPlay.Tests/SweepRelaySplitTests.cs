using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepRelaySplitTests
{
    [Theory]
    [InlineData("7/5,6,5,6/4,5,4,3/5,4,3,2/6,5,4,3/7")]
    [InlineData("2/4,3,4,3/5,4,5,6/4,5,6,7/3,4,5,6/2")]
    [InlineData("1/8,2,3,2/4,3,4,3/5,4,5,4/6,5,6,2/7")]
    [InlineData("8/1,7,6,7/5,6,5,6/4,5,4,5/3,4,3,7/2")]
    public void CrossingWithoutALockKeepsEachFourButtonSweepIntact(string keys)
    {
        var chart = SimaiParser.ParseChart($"(162){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var relay = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)),
            s => s.Kind == PatternKind.SweepRelay);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        HandSide? previous = null;
        foreach (var group in relay.Demands.Skip(1).SkipLast(1).Chunk(4))
        {
            var sweep = group.Select(d => strokes[d.Id]).ToArray();
            var hand = Assert.Single(sweep.Select(s => s.Hand).Distinct());
            Assert.NotEqual(previous, hand);
            Assert.All(sweep.Zip(sweep.Skip(1)), pair => Assert.Equal(pair.First.NoteId, pair.Second.SweepFromNoteId));
            previous = hand;
        }
    }

    [Theory]
    [InlineData("3/8,2,1,2/8,1,8,7h[#1]/1", HandSide.Left)]
    [InlineData("6/1,7,8,7/1,8,1,2h[#1]/8", HandSide.Right)]
    [InlineData("4/2,3,4,3/5,4,5,4/6,5,6,5/7,6,7,6/8,7,8,7/1,8,1,2h[#0.25]/6,,,8h[#0.25]", HandSide.Right)]
    [InlineData("5/7,6,5,6/4,5,4,5/3,4,3,4/2,3,2,3/1,2,1,2/8,1,8,7h[#0.25]/3,,,1h[#0.25]", HandSide.Left)]
    public void EndsOnAHoldWithoutSplittingTheLastFourKeys(string keys, HandSide finish)
    {
        var chart = SimaiParser.ParseChart($"(162){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var relay = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)),
            s => s.Kind == PatternKind.SweepRelay);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        var steps = relay.Demands.Select(d => strokes[d.Id]).ToArray();
        var groups = (steps.Length - 2) / 4;
        Assert.Equal(3 * groups, steps.Count(s => s.SweepFromNoteId.HasValue));
        Assert.All(steps[^5..^1], s => Assert.Equal(steps[^2].Hand, s.Hand));
        Assert.NotEqual(steps[^2].Hand, steps[^1].Hand);
        Assert.All(plan.Strokes.Where(s => chart.Notes[s.NoteId].Time > relay.Demands[^1].Start &&
            chart.Notes[s.NoteId].Kind == NoteKind.Hold), s => Assert.NotEqual(steps[^2].Hand, s.Hand));
        Assert.Contains(TechniqueCandidates.For(relay, refineSweepTiming: true),
            c => c.Hands[^2] == finish && c.Hands[^3] != c.Hands[^4]);
    }
}
