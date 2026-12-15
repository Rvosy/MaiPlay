using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanHoldSweepTests
{
    [Theory]
    [InlineData("(110){64}1/8,2,3h[32:3],E")]
    [InlineData("(110){64}1/8,7,6h[32:3],E")]
    [InlineData("(120){64}4/5,6,7h[32:3],E")]
    [InlineData("(120){64}4/5,3,2h[32:3],E")]
    public void ChordSweepsIntoAHoldInEitherDirection(string source) =>
        PlanAssert.Solved(HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1)));

    [Theory]
    [InlineData("(200){32}Ch[#1]/8,1,2,3,4h[#0.2],E")]
    [InlineData("(200){32}Ch[#1]/1,8,7,6,5h[#0.2],E")]
    [InlineData("(240){32}Ch[#1]/3,2,1,8,7h[#0.2],E")]
    [InlineData("(240){32}Ch[#1]/6,7,8,1,2h[#0.2],E")]
    public void FreeHandSweepsOnTheOuterRingUntilTheHold(string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1));
        PlanAssert.Solved(plan);
        var hold = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        var centre = Assert.Single(plan.Strokes, s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        Assert.NotEqual(centre.Hand, hold.Hand);
        Assert.Equal(plan.Chart.Notes[hold.NoteId].StartPosition <= 4 ? HandSide.Right : HandSide.Left, hold.Hand);
        var previous = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Tap)
            .MaxBy(s => plan.Chart.Notes[s.NoteId].Time)!;
        Assert.Equal(previous.Hand, hold.Hand);
        for (var i = 0; i <= 10; i++)
        {
            var time = previous.Start + (hold.Start - previous.Start) * i / 10;
            var pose = plan.Replay.PoseAt(hold.Hand, time)!;
            Assert.True(pose.Position.DistanceTo(default) >= 1.1, $"Sweep left the outer ring at {time}.");
            Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Button);
        }
    }

    [Theory]
    [InlineData("(110){64}1/8,2,3h[#0.5],,,2,,,2,E")]
    [InlineData("(110){64}8/1,7,6h[#0.5],,,7,,,7,E")]
    [InlineData("(110){64}5/4,6,7h[#0.5],,,6,,,6,E")]
    [InlineData("(110){64}4/5,3,2h[#0.5],,,3,,,3,E")]
    public void SettlesOnTheHeldButtonAndLeavesTheEntryNeighbourPlayable(string source)
    {
        var chart = SimaiParser.ParseChart(source, first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hold = chart.Notes.Single(n => n.Kind == NoteKind.Hold);
        var holding = Assert.Single(plan.Strokes, s => s.NoteId == hold.Id);
        var neighbour = chart.Notes.Last().StartPosition.ToString();
        for (var time = hold.Time + .06; time < hold.EndTime - .1; time += .02)
        {
            var pose = plan.Replay.PoseAt(holding.Hand, time)!;
            var buttons = pose.Contacts.Where(c => c.Channel == InputChannel.Button)
                .SelectMany(c => ContactMapper.AreasAt(c.Channel,
                    new(pose.Position.X + c.Offset.X, pose.Position.Y + c.Offset.Y), c.Radius)).ToHashSet();
            Assert.Contains(hold.StartPosition.ToString(), buttons);
            Assert.DoesNotContain(neighbour, buttons);
        }
    }

    [Theory]
    [InlineData("(120){64}1b,8/2,3/7,4h[#3.40625]/6,5$<3[0.5##3.375]>5[#2.5],E")]
    [InlineData("(120){64}8b,1/7,6/2,5h[#3.40625]/3,4$>6[0.5##3.375]<4[#2.5],E")]
    [InlineData("(120){64}4b,3/5,6/2,7/1h[#3.40625],8$>2[0.5##3.375]<8[#2.5],E")]
    [InlineData("(120){64}5b,6/4,3/7,2/8h[#3.40625],1$<7[0.5##3.375]>1[#2.5],E")]
    public void SplitsFromOneHeadAndKeepsOneHandOnTheHold(string source)
    {
        var chart = SimaiParser.ParseChart(source, first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        var star = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Tap && chart.Notes[s.NoteId].IsStar);
        Assert.NotEqual(hold.Hand, star.Hand);
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
            for (var i = 0; i <= 20; i++)
            {
                var time = 1.03125 + (1.09375 - 1.03125) * i / 20;
                var pose = plan.Replay.PoseAt(hand, time)!;
                Assert.True(pose.Position.DistanceTo(default) >= 1.1, $"Sweep left the outer ring at {time}.");
                Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Button);
            }
    }
}
