using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanTouchHoldTests
{
    [Theory]
    [InlineData("B2h[#1]/B3h[#1]/E3h[#1]/B6h[#1]/B7h[#1]/E7h[#1]")]
    [InlineData("B8h[#1]/B1h[#1]/E1h[#1]/B4h[#1]/B5h[#1]/E5h[#1]")]
    public void BothHandsHoldTheSidesWithoutReleasingTheCentre(string targets)
    {
        var chart = SimaiParser.ParseChart($"(150){{4}}Ch[#1.9],{targets},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => e.Note.Source)));
        Assert.Equal(2, plan.Strokes.Count);
        var pivot = plan.Replay.Events.First(e => e.Area == "C").Source;
        var centre = plan.Replay.Events.Where(e => e.Area == "C" && e.Source == pivot).ToArray();
        Assert.Equal(2, centre.Length);
        Assert.True(centre[0].IsDown && !centre[1].IsDown);
        Assert.True(centre[1].Time - centre[0].Time > 1.8);
    }

    [Fact]
    public void OneHandCoversAGroupAndTheOtherMaySweep()
    {
        var chart = SimaiParser.ParseChart("(170){4}B4h[#1.7]/E4h[#1.7]/E5h[#1.7],{24}B2,B1,B8,B7,B6,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var anchor = Assert.Single(plan.Strokes, s => s.Method == "cluster-hold");
        Assert.All(plan.Strokes.Where(s => s.Start > anchor.Start), s => Assert.NotEqual(anchor.Hand, s.Hand));
    }
}
