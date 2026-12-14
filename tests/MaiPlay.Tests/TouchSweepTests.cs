using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class TouchSweepTests
{
    [Theory]
    [InlineData("1b/E1f/7b/E8,2b/E2f/6b/E7,3b/E3f/5b/E6,4b/E4f/E5", "1h[#1]/5h[#1]")]
    [InlineData("2/E2/8/E1,3/E3/7/E8,4/E4/6/E7,E6/5/E5", "8h[#1]/4h[#1]")]
    public void PalmsFollowBothRowsAndLeaveForTheirOwnSide(string sweep, string holds)
    {
        var chart = SimaiParser.ParseChart($"(180){{32}}{sweep},,,,,{holds},E", first: 1.001);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var start = chart.Notes[0].Time;
        var finish = chart.Notes.Last(n => n.Kind == NoteKind.Touch).Time;
        foreach (var hand in plan.Tracks)
        {
            for (var t = start; t <= finish; t += PlaybackSession.LogicStep)
            {
                var pose = plan.Replay.PoseAt(hand.Hand, t)!;
                Assert.NotEmpty(pose.Contacts);
                Assert.All(pose.Contacts, c => Assert.Equal(InputChannel.Touch, c.Channel));
            }
            var hold = Assert.Single(plan.Strokes, s => s.Hand == hand.Hand && chart.Notes[s.NoteId].Kind == NoteKind.Hold);
            Assert.Equal(hand.Hand == HandSide.Left, chart.Notes[hold.NoteId].StartPosition > 4);
        }
        foreach (var tap in chart.Notes.Where(n => n.Kind == NoteKind.Tap))
        {
            Assert.DoesNotContain(plan.Strokes, s => s.NoteId == tap.Id);
            Assert.Contains(plan.Replay.Events, e => e.IsDown && e.Area == $"A{tap.StartPosition}" &&
                Math.Abs(e.Time - tap.Time) <= 1d / 60);
        }
    }

    [Theory]
    [InlineData("3b,2b,1b,8b,7b,6b,5b")]
    [InlineData("6b,7b,8b,1b,2b,3b,4b")]
    public void FastPartialRingStaysOnOneHandAcrossTwelveOClock(string passage)
    {
        var chart = SimaiParser.ParseChart($"(168){{64}}{passage},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.Single(plan.Strokes.Select(s => s.Hand).Distinct());
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Touch, s.Channel));
        Assert.Equal(6, plan.Strokes.Count(s => s.SweepFromNoteId != null));
    }

    [Theory]
    [InlineData("(210){4}5w1[8:1],{32}5b,B5,Cf,B1,,,,,3/7,E")]
    [InlineData("(186){4}7x-3[16:1]*w3[16:1]/E8,7b/Cf,E")]
    public void PullReachesBothTheCenterAndTheEndOfTheFan(string text)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(text, first: 1.003));
        HumanHoldSweepTests.Verify(plan);
        var wifi = Assert.Single(plan.Chart.Notes, n => n.SlidePath?.IsWifi == true);
        Assert.Equal(2, plan.Strokes.Count(s => s.NoteId == wifi.Id));
        var center = Assert.Single(plan.Chart.Notes, n => n.TouchArea == "C");
        Assert.Contains(plan.Replay.Events, e => e.Area == "C" && e.IsDown && Math.Abs(e.Time - center.Time) <= .15);
    }

    [Fact]
    public void LastButtonOfSweepAlsoLeadsAStraightSlideAcrossCenter()
    {
        var chart = SimaiParser.ParseChart("(211){32}3-7[32:2]/7,2,1,8,7,6,5,4,1b>8[4:14]/Cf/3b<8[4:14],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var line = Assert.Single(chart.Notes, n => n.SlidePath?.Segments is [{ Shape: "-" }]);
        var pull = Assert.Single(plan.Strokes, s => s.NoteId == line.Id);
        var tap = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Tap && n.Time == chart.Notes[^1].Time && n.StartPosition == 3);
        var last = Assert.Single(plan.Strokes, s => s.NoteId == tap.Id);
        Assert.Equal(last.Hand, pull.Hand);
        Assert.Contains(plan.Replay.Events, e => e.IsDown && e.Area == "C" && e.Time >= pull.Start && e.Time <= pull.End);
    }
}
