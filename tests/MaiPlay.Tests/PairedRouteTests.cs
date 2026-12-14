using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PairedRouteTests
{
    [Theory]
    [InlineData("6pp5[0.26##1.4]>5[#1.2],4qq5[0.26##1.37]<5[#1.2]")]
    [InlineData("3qq4[0.26##1.4]>4[#1.2],5pp4[0.26##1.37]<4[#1.2]")]
    [InlineData("8qq1[0.3##3.87],4qq5[0.3##3.84]")]
    public void TwoLoopsClearTheMiddleThenReleaseBeforeTheCommonFinish(string text)
    {
        var chart = SimaiParser.ParseChart($"(200){{#0.03}}{text},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var last = slides.Min(n => n.EndTime);
        foreach (var hand in plan.Tracks)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == hand.Hand && s.Technique == HandTechnique.Slide)
                .OrderBy(s => s.Start).ToArray();
            Assert.True(strokes.Length >= 2);
            var release = strokes[^2].End;
            var resume = strokes[^1].Start;
            Assert.True(resume - release > .125);
            var waiting = (resume + release) / 2;
            Assert.Empty(plan.Replay.PoseAt(hand.Hand, waiting)!.Contacts);
            if (slides.All(n => n.SlidePath!.Segments.Count == 2))
            {
                var left = plan.Replay.PoseAt(HandSide.Left, waiting)!;
                var right = plan.Replay.PoseAt(HandSide.Right, waiting)!;
                Assert.True(left.Position.DistanceTo(right.Position) >= 2 * ContactTrajectoryCompiler.PalmHalfLength - 1e-6);
            }
            Assert.InRange(strokes[^1].End, last - .25, last + .25);
        }
    }

    [Theory]
    [InlineData("1pp4[0.26##1.28]*qq6[0.26##1.28]")]
    [InlineData("8qq5[0.26##1.28]*pp3[0.26##1.28]")]
    public void SharedHeadLoopsUseTheHandOnEachSideOfTheCircle(string text)
    {
        var chart = SimaiParser.ParseChart($"(195){{4}}{text},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.NotEqual(slides[0].Hand, slides[1].Hand);
        Assert.Equal(slides[0].Start, slides[1].Start, 6);
        for (var t = slides.Max(s => s.Start); t < slides.Min(s => s.End); t += PlaybackSession.LogicStep)
        {
            var left = plan.Replay.PoseAt(HandSide.Left, t)!;
            var right = plan.Replay.PoseAt(HandSide.Right, t)!;
            Assert.True(left.Position.X < right.Position.X);
            Assert.True(left.Position.DistanceTo(right.Position) >= 2 * ContactTrajectoryCompiler.PalmHalfLength - 1e-6);
        }
    }

    [Theory]
    [InlineData("8-4[0.35##1.05]pp5[#1.05]*-4[0.35##1.05]qq3[#1.05],,,A8,C")]
    [InlineData("1-5[0.35##1.05]qq4[#1.05]*-5[0.35##1.05]pp6[#1.05],,,A1,C")]
    public void SecondHandJoinsAfterSharedStemAndTouch(string text)
    {
        var chart = SimaiParser.ParseChart($"(180){{#0.35}}{text},E", first: 1.001);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.Start).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.NotEqual(slides[0].Hand, slides[1].Hand);
        var center = chart.Notes.Single(n => n.TouchArea == "C");
        var side = chart.Notes.Single(n => n.TouchArea.StartsWith('A'));
        Assert.True(slides[0].Start < side.Time && slides[1].Start > center.Time);
        Assert.Contains(plan.Strokes, s => s.NoteId == side.Id && s.Hand == slides[1].Hand);
        var atJoin = slides[1].Start;
        var lead = plan.Replay.PoseAt(slides[0].Hand, atJoin)!;
        var joining = plan.Replay.PoseAt(slides[1].Hand, atJoin)!;
        Assert.True(lead.Position.DistanceTo(joining.Position) >= 2 * ContactTrajectoryCompiler.PalmHalfLength - 1e-6);
        Assert.Contains(plan.Replay.Events, e => e.Area == "C" && e.IsDown &&
            Math.Abs(e.Time - center.Time) < .15 && plan.Replay.HandForSource(e.Source) == slides[0].Hand);
    }

    [Theory]
    [InlineData("1z5[0.28##1.4],1s5[0.28##1.12]")]
    [InlineData("4s8[0.28##1.4],4z8[0.28##1.12]")]
    public void OppositeZigzagsStayOnTheirOwnSides(string text)
    {
        var chart = SimaiParser.ParseChart($"(180){{#0.28}}{text},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var start = chart.Notes.Max(n => n.SlideStartTime);
        var end = chart.Notes.Max(n => n.EndTime);
        for (var t = start + .1; t < end - .1; t += PlaybackSession.LogicStep)
        {
            var l = plan.Replay.PoseAt(HandSide.Left, t)!;
            var r = plan.Replay.PoseAt(HandSide.Right, t)!;
            Assert.NotEmpty(l.Contacts);
            Assert.NotEmpty(r.Contacts);
            Assert.True(l.Position.X < r.Position.X);
            Assert.True(l.Position.DistanceTo(r.Position) >= 2 * ContactTrajectoryCompiler.PalmHalfLength - 1e-6);
        }
    }

    [Fact]
    public void CrossedArcsReturnContinuouslyAlongOpposingLines()
    {
        var chart = SimaiParser.ParseChart("(185){12}3b>7[4:1]/7b<3[4:1],3b/7b,3b/7b,3b-7[12:2]/7b-3[12:2],E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var seams = plan.Diagnostics!.SlideConnections;
        Assert.Equal(2, seams.Count);
        Assert.All(seams, seam => Assert.True(seam.Continuous));
        foreach (var hand in plan.Tracks)
        {
            var end = hand.Frames[^1].Position;
            Assert.Equal(hand.Hand == HandSide.Left, end.X < 0);
        }
    }
}
