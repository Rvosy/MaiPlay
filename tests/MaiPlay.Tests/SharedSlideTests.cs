using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SharedSlideTests
{
    [Theory]
    [InlineData("3v6[0.28##4]/6v3[0.28##4]")]
    [InlineData("2v7[0.28##3.5]/7v2[0.28##3.5]")]
    [InlineData("2z6[0.28##4],7s3[0.28##3.9]")]
    [InlineData("7s3[0.28##4],2z6[0.28##3.9]")]
    public void OnePalmClearsBothCentersThenWaitsForSeparateTails(string notes)
    {
        var chart = SimaiParser.ParseChart($"(180){{#0.1}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.Start).ToArray();
        Assert.Equal(3, slides.Length);
        Assert.NotEqual(slides[1].Hand, slides[2].Hand);
        Assert.True(slides[1].Start - slides[0].End > 1);
        Assert.Contains(plan.Replay.Events, e => e.IsDown && e.Area == "C" &&
            e.Time >= slides[0].Start && e.Time <= slides[0].End);
        AssertWaiting(plan, slides[1].Start);
        foreach (var s in slides[1..])
            Assert.Equal(s.Hand == HandSide.Left, plan.Replay.PoseAt(s.Hand, s.End)!.Position.X < 0);
    }

    [Theory]
    [InlineData("2pp8[0.3##1.75],6qq8[0.3##1.55]")]
    [InlineData("7qq1[0.3##1.75],3pp1[0.3##1.55]")]
    public void CommonLoopKeepsOnlyOneHandOnTheSharedRing(string notes)
    {
        var chart = SimaiParser.ParseChart($"(180){{#0.2}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var strokes = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.End).ToArray();
        Assert.Equal(4, strokes.Length);
        var t = (strokes[0].End + strokes[1].End) / 2;
        Assert.Empty(plan.Replay.PoseAt(strokes[0].Hand, t)!.Contacts);
        Assert.NotEmpty(plan.Replay.PoseAt(strokes[1].Hand, t)!.Contacts);
        Assert.NotEqual(strokes[2].Hand, strokes[3].Hand);
        AssertWaiting(plan, strokes[2].Start);
    }

    private static void AssertWaiting(HandPlan plan, double resume)
    {
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(resume - PlaybackSession.LogicStep);
        foreach (var note in plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide))
        {
            var item = session.SlideTrace.Last(t => t.NoteId == note.Id);
            Assert.Equal(note.SlidePath!.Segments.Count - 1, item.Segment);
            Assert.InRange(item.RemainingAreas, 1, 2);
        }
    }

    [Theory]
    [InlineData(1, 8, -3, "0.123")]
    [InlineData(8, 1, 3, "0.145")]
    [InlineData(3, 2, -3, "0.105")]
    public void ParallelChordsUseOneInnerCircleAndOneSharedExit(int first, int second, int stride, string time)
    {
        string Chain(int key) => key + string.Concat(Enumerable.Range(1, 7).Select(i =>
            $"-{(key + stride * i + 23) % 8 + 1}[{(i == 1 ? "0.25##" : "#")}{(i == 7 ? "2.4" : time)}]"));
        var chart = SimaiParser.ParseChart($"(200){{4}}{Chain(first)}/{Chain(second)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.Start).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Equal(slides[0].Hand, slides[1].Hand);
        Assert.True(slides[1].Start - slides[0].End > 1);
        AssertWaiting(plan, slides[1].Start);
    }

    [Theory]
    [InlineData("2<2[0.18##3]*<2[0.18##3.1]>2[#2.9]")]
    [InlineData("7>7[0.18##3]*>7[0.18##3.1]<7[#2.9]")]
    public void OverlappingRingsShareTheOutboundLoopAndReverseOnTheSameHand(string notes)
    {
        var chart = SimaiParser.ParseChart($"(180){{4}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var moves = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.Start).ToArray();
        Assert.Equal(5, moves.Length);
        Assert.All(moves.Zip(moves.Skip(1)), pair =>
        {
            Assert.NotEqual(pair.First.Hand, pair.Second.Hand);
            Assert.True(pair.First.End <= pair.Second.Start);
        });
        var turn = moves[2];
        var shortTrack = chart.Notes.First(n => n.SlidePath?.Segments.Count == 1);
        var hit = plan.Results.Single(r => r.Note.Id == shortTrack.Id);
        Assert.InRange(hit.Time, turn.Start, turn.End);
    }
}
