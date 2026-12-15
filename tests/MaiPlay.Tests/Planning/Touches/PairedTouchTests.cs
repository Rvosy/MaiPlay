using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PairedTouchTests
{
    [Fact]
    public void RestrikesCanLeadDirectlyIntoBothSlidesAndTheirTouchGroup()
    {
        var chart = SimaiParser.ParseChart("(196){4}1-5[8:1]/7-3[8:1],1b/Cf/B3/B5/7b,E", first: 1.142857143);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.NotEqual(slides[0].Hand, slides[1].Hand);
        Assert.Equal(slides[0].Start, slides[1].Start);
        Assert.DoesNotContain(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        Assert.Equal(3, plan.Diagnostics!.CoveredDemands.Count);
        Assert.All(slides, slide =>
        {
            var hits = plan.Strokes.Where(s => s.Hand == slide.Hand && s.Channel == InputChannel.Button).ToArray();
            Assert.Equal(2, hits.Length);
            Assert.True(hits[^1].End < slide.Start);
            Assert.Equal(chart.Notes[slide.NoteId].StartPosition, chart.Notes[hits[^1].NoteId].StartPosition);
        });
    }
}
