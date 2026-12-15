using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SymmetricSlideTests
{
    [Theory]
    [InlineData(264, 1.003, "1-5[8:1]/8-4[8:1],1/8")]
    [InlineData(230, 1.001, "4-8[8:1]/5-1[8:1],4/5")]
    [InlineData(255, 1.002, "1<5[8:1]/8>4[8:1],1/8")]
    public void FastPairsClearBothTailsOnTimeAfterRestrikingTheHeads(int bpm, double first, string source)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"({bpm}){{4}}{source},E", first: first));
        PlanAssert.Solved(plan);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Equal(slides[0].Start, slides[1].Start, 7);
        Assert.Equal(slides[0].End, slides[1].End, 7);
        var model = new HumanMotionModel();
        foreach (var s in slides)
        {
            var note = plan.Chart.Notes[s.NoteId];
            var strike = plan.Strokes.Last(p => p.Hand == s.Hand && p.Channel == InputChannel.Button);
            Assert.Equal(note.StartPosition, plan.Chart.Notes[strike.NoteId].StartPosition);
            var button = plan.Replay.PoseAt(s.Hand, strike.End)!;
            var entry = plan.Replay.PoseAt(s.Hand, s.Start)!;
            Assert.Empty(button.Contacts);
            Assert.True(s.Start >= strike.End + model.ButtonTransferTime(button.Position, entry.Position) - 1e-8);
            Assert.InRange(plan.Results.Single(r => r.Note.Id == note.Id).DifferenceSeconds!.Value, -.03, 1d / 60);
            if (note.SlidePath!.Segments[0].Shape == "-")
                Assert.Contains(plan.Replay.Events, e => e.Area == "C" && e.IsDown && e.Time > s.Start &&
                    e.Time <= note.SlideStartTime + note.Duration / 2 + PlaybackSession.LogicStep);
        }
    }

    [Theory]
    [InlineData(155, 1.003, "4v2[8:1]/5v7[8:1],2V48[4:1]/7V51[4:1],,,,,2b/7b", 8, 1)]
    [InlineData(182, 1.001, "5v7[8:1]/4v2[8:1],7V51[4:1]/2V48[4:1],,,,,7b/2b", 8, 1)]
    [InlineData(210, 1.002, "1v3[8:1]/8v6[8:1],3V15[4:1]/6V84[4:1],,,,,3b/6b", 5, 4)]
    public void LinkedTurnsStayOnTheirOwnSideAndTakeTheOppositeTail(int bpm, double first, string pair,
        int leftTail, int rightTail)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"({bpm}){{8}}{pair},E", first: first));
        PlanAssert.Solved(plan);
        var links = plan.Diagnostics!.SlideConnections;
        Assert.Equal(2, links.Count);
        Assert.All(links, link => Assert.True(link.Continuous));
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(4, slides.Length);
        var start = slides.Min(s => s.Start);
        var end = slides.Max(s => s.End);
        var motion = PlayerMotion.ForReplay(plan.Replay);
        foreach (var slide in slides)
        {
            var note = plan.Chart.Notes[slide.NoteId];
            Assert.Equal(note.SlideStartTime, slide.Start, 7);
            Assert.Equal(note.EndTime, slide.End, 7);
            Assert.InRange(plan.Results.Single(e => e.Note.Id == note.Id).DifferenceSeconds!.Value, -.04, 0);
        }
        foreach (var track in plan.Tracks)
        {
            var frames = track.Frames.Where(f => f.Time >= start && f.Time < end).ToArray();
            var left = track.Hand == HandSide.Left;
            Assert.All(frames, f =>
            {
                Assert.NotEmpty(f.Contacts);
                Assert.True(left ? f.Position.X < 0 : f.Position.X > 0);
                Assert.False(PlayerMotion.Overlap(motion.At(f.Time)));
            });
            var tail = left ? leftTail : rightTail;
            var last = slides.Last(s => s.Hand == track.Hand);
            Assert.NotEqual(plan.Chart.Notes[last.NoteId].EndPosition, tail);
            Assert.Contains(plan.Replay.Events, e => e.IsDown && e.Area == $"A{tail}" &&
                e.Time > last.Start && e.Time < end && plan.Replay.HandForSource(e.Source) == track.Hand);
        }
    }

    [Theory]
    [InlineData("1p5[4:1]/8q4[4:1]", 0)]
    [InlineData("1>6[4:1]/8<3[4:1]", 0)]
    [InlineData("4v2V48[4:1]/5v7V51[4:1]", 0)]
    [InlineData("5v3[8:1]/6v8[8:1],3V51[4:1]/8V62[4:1],,,,,3b/8b", 1)]
    [InlineData("1-5[8:1]/8-4[8:1],5-1[4:1]/4-8[4:1]", 0)]
    public void SplitFollowsTheReflectionAxisAcrossShapes(string pair, int rotation)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(155){{8}}{pair},E", first: 1.003));
        PlanAssert.Solved(plan);
        var normal = SlidePath.Polar(rotation * Math.PI / 4, 1);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.All(slides, s => Assert.Equal("symmetric-slide", s.Method));
        var left = plan.Replay.TrackFor(HandSide.Left)!;
        var right = plan.Replay.TrackFor(HandSide.Right)!;
        var start = slides.Min(s => s.Start);
        var end = slides.Max(s => s.End);
        var frames = left.Frames.Where(f => f.Time >= start && f.Time <= end).ToArray();
        Assert.NotEmpty(frames);
        foreach (var f in frames)
        {
            var p = f.Position;
            var q = HumanMotionModel.PositionAt(right.Frames, f.Time);
            var mid = ChartPoint.Lerp(p, q, .5);
            Assert.Equal(0, mid.X * normal.X + mid.Y * normal.Y, 7);
            Assert.True(p.X * normal.X + p.Y * normal.Y < 0);
            Assert.Equal(p.DistanceTo(default), q.DistanceTo(default), 7);
        }
    }

    [Theory]
    [InlineData("2V48[4:1]/7V52[4:1]")] // 只在前半段对称
    [InlineData("2V48[8:1]/7V51[4:1]")]
    [InlineData("4v2[8:1]V48[4:1]/5v7[4:1]V51[8:1]")] // 等长，折点不同拍
    [InlineData("4v2[8:1]/5v7[8:1],2V48[4:1]")] // 单边接星
    [InlineData("1p5[4:1]/8q4[4:1],,2b/7b")] // 起滑时双手要打键
    [InlineData("1-5[4:1]/8-4[4:1]")] // 已经同步分侧
    [InlineData("4-1[#2.05]<5[#2.4]/5-8[#2.05]>4[#2.4]")] // 已经预划并留尾
    public void PreserveTheOriginalRouteWhenTimingGeometryOrHandsDoNotMatch(string pair)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(155){{8}}{pair},E", first: 1.003));
        PlanAssert.Solved(plan);
        Assert.DoesNotContain(plan.Strokes, s => s.Method == "symmetric-slide");
    }
}
