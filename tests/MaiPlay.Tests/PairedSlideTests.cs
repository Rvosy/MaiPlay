using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PairedSlideTests
{
    [Theory]
    [InlineData(160, "1s5[8:1]/8z4[8:1]")]
    [InlineData(185, "1s5[8:1]/8z4[8:1]")]
    [InlineData(202, "8z4[8:1]/1s5[8:1]")]
    [InlineData(220, "1s5[8:1]/8z4[8:1]")]
    [InlineData(250, "8z4[8:1]/1s5[8:1]")]
    public void MirroredSlidesContinueTheSweepAndTheRestrike(int bpm, string pair)
    {
        var source = $"({bpm}){{24}}4/5,3/6,2/7,{{4}}{pair},1b/8b,E";
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1.003));
        Assert.True(plan.IsSolved);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Equal(slides[0].Start, slides[1].Start, 7);
        Assert.Equal(slides[0].End, slides[1].End, 7);
        Assert.Empty(plan.Diagnostics!.CoveredDemands);
        foreach (var slide in slides)
        {
            var button = plan.Chart.Notes[slide.NoteId].StartPosition;
            Assert.Equal(button == 1 ? HandSide.Right : HandSide.Left, slide.Hand);
            var strikes = plan.Strokes.Where(s => s.Channel == InputChannel.Button &&
                plan.Chart.Notes[s.NoteId].StartPosition == button).ToArray();
            Assert.Equal(2, strikes.Length);
            Assert.All(strikes, s => Assert.Equal(slide.Hand, s.Hand));
            Assert.True(strikes[^1].End < slide.Start);
        }
        foreach (var track in plan.Tracks)
        {
            var solo = PlanVerification.Replay(plan.Chart, new HandReplay([track]), default);
            Assert.DoesNotContain(solo.Results, e => e.Note.Kind == NoteKind.Slide && e.Grade == AchievementGrade.Perfect);
        }
        var l = plan.Replay.TrackFor(HandSide.Left)!;
        var r = plan.Replay.TrackFor(HandSide.Right)!;
        foreach (var frame in l.Frames.Where(f => f.Time >= slides[0].Start && f.Time <= slides[0].End))
            Assert.True(frame.Position.X < HumanMotionModel.PositionAt(r.Frames, frame.Time).X);
    }

    [Theory]
    [InlineData("1s5[4:1]/5s1[4:1]")]
    [InlineData("2z6[4:1]/6z2[4:1]")]
    [InlineData("8-4[4:1]/4-8[4:1]")]
    [InlineData("4w8[0.266666##1.733333]/5w1[0.266666##1.733333]")]
    public void OpposingTracksAndNeighboringFansFinishBothStars(string pair)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(150){pair},E", first: 1));
        Assert.True(plan.IsSolved);
        var strokes = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, strokes.Select(s => s.NoteId).Distinct().Count());
        Assert.Equal(2, strokes.Select(s => s.Hand).Distinct().Count());
        Assert.True(strokes.Max(s => s.Start) < strokes.Min(s => s.End));
        Assert.All(plan.Diagnostics!.Patterns, p => Assert.Equal(p.Detected, p.Solved));
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics.TechniqueUsage.Values.Sum());
    }

    [Theory]
    [InlineData(185, 4)]
    [InlineData(202, 0)]
    [InlineData(220, 1)]
    [InlineData(250, 0)]
    public void CrossingSlidesLeaveTimeToReachBothButtonsOfTheNextChord(int bpm, int rotation)
    {
        int K(int button) => (button + rotation - 1) % 8 + 1;
        var source = $"({bpm}){{8}}{K(1)}/{K(8)},{K(1)}b-{K(5)}[8:1]/{K(8)}b-{K(4)}[8:1],{K(2)}/{K(7)}," +
            $"{{16}}{K(1)}b/{K(8)}b,,,{K(3)}/{K(6)},,,{{8}}{K(1)}/{K(8)},{K(2)}b/{K(7)}b,{K(2)}b/{K(7)}b,E";
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1.003));
        Assert.True(plan.IsSolved);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.NotEqual(slides[0].Hand, slides[1].Hand);
        Assert.Equal(slides[0].Start, slides[1].Start, 7);
        Assert.Equal(slides[0].End, slides[1].End, 7);

        var chord = plan.Strokes.Where(s => s.Start > slides[0].End).Take(2).ToArray();
        Assert.Equal(2, chord.Length);
        Assert.Equal(chord[0].Start, chord[1].Start, 7);
        foreach (var slide in slides)
        {
            var button = Assert.Single(chord, s => s.Hand == slide.Hand);
            var key = plan.Chart.Notes[slide.NoteId].StartPosition == K(1) ? K(3) : K(6);
            Assert.Equal(key, plan.Chart.Notes[button.NoteId].StartPosition);
            var frames = plan.Replay.TrackFor(slide.Hand)!.Frames;
            var strike = Assert.Single(frames, f => Math.Abs(f.Time - button.Start) < 1e-8);
            Assert.Equal(SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius), strike.Position);
            Assert.Contains(strike.Contacts, c => c.Channel == InputChannel.Button);
        }
        Assert.All(plan.Diagnostics!.Patterns, p => Assert.Equal(p.Detected, p.Solved));
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics.TechniqueUsage.Values.Sum());
    }
}
