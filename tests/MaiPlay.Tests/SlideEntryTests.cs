using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SlideEntryTests
{
    [Theory]
    [InlineData("(180){4}1/8-5[8:1]*-6[8:1],8w4[8:1],8,{16}1/5,2/6,3/7,4/8,E", 1)]
    [InlineData("(205){4}2b/8<5[8:1]*>3[8:1],8w4b[8:1],D1/A8f/D8,2/6,1b/8b,E", 1.36585366)]
    public void WifiUsesBothPalmsAndReleasesBeforeFollowingButtons(string source, double first)
    {
        var chart = SimaiParser.ParseChart(source, first: first);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var wifi = chart.Notes.Single(n => n.SlidePath?.IsWifi == true);
        var pull = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        Assert.Equal(2, pull.Length);
        Assert.NotEqual(pull[0].Hand, pull[1].Hand);
        Assert.Equal(pull[0].Start, pull[1].Start);
        var next = chart.Notes.Where(n => n.Kind == NoteKind.Tap && n.Time > wifi.EndTime).Take(2).ToArray();
        Assert.All(next, key =>
        {
            var strike = Assert.Single(plan.Strokes, s => s.NoteId == key.Id);
            Assert.Equal(InputChannel.Button, strike.Channel);
            Assert.All(pull, s => Assert.True(s.End < strike.Start));
        });
        foreach (var touch in chart.Notes.Where(n => n.Kind == NoteKind.Touch))
            Assert.Contains(plan.Diagnostics!.CoveredDemands, c => c.DemandId == touch.Id && c.ActionDemandIds.Contains(wifi.Id));
    }

    [Theory]
    [InlineData("(199){4}1-4b[8:1]/8-5b[8:1],1/Cf/B3/E3/D3/B6/E7/D7/8,{8}1/8,2/7,E")]
    [InlineData("(199){4}4-1b[8:1]/5-8b[8:1],4/Cf/B2/E3/D3/B7/E7/D7/5,{8}4/5,3/6,E")]
    public void EachHandRestrikesItsSlideHeadThenPullsThroughTheTouchGroup(string source)
    {
        var chart = SimaiParser.ParseChart(source, first: 1.92462312);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var pulls = slides.Select(slide =>
        {
            var key = chart.Notes.Single(n => n.Kind == NoteKind.Tap && n.StartPosition == slide.StartPosition &&
                Math.Abs(n.Time - slide.SlideStartTime) < 1e-8);
            var strike = Assert.Single(plan.Strokes, s => s.NoteId == key.Id);
            var pull = Assert.Single(plan.Strokes, s => s.NoteId == slide.Id);
            Assert.Equal(InputChannel.Button, strike.Channel);
            Assert.Equal(strike.Hand, pull.Hand);
            Assert.True(strike.End < pull.Start);
            return pull;
        }).ToArray();
        Assert.NotEqual(pulls[0].Hand, pulls[1].Hand);
        Assert.True(pulls.Max(s => s.Start) < pulls.Min(s => s.End));
        Assert.DoesNotContain(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        Assert.All(chart.Notes.Where(n => n.Kind == NoteKind.Touch), n =>
            Assert.Contains(plan.Diagnostics!.CoveredDemands, c => c.DemandId == n.Id && c.ActionDemandIds.Count == 2));
    }

    [Fact]
    public void LocalProbeAllowsTouchMajorityButNotAnUnrelatedSensor()
    {
        var chart = SimaiParser.ParseChart("(200){4}D1/A8/D8/D4,E", first: 1);
        var probe = new DemandCoverageProbe(chart);
        InputEvent[] input = [new(1, InputChannel.Touch, "D1", true), new(1, InputChannel.Touch, "A8", true)];
        Assert.True(probe.IsCoveredTogether(chart.Notes.Where(n => n.TouchArea != "D4"), input));
        Assert.False(probe.IsCoveredTogether(chart.Notes, input));
    }
}
