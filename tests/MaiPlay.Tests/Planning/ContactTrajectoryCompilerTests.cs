using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class ContactTrajectoryCompilerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(.06)]
    [InlineData(.12)]
    public void ClippedSlideKeepsStrictFrameOrderAndPerfectJudgementAfterTimingShift(double shift)
    {
        var chart = SimaiParser.ParseChart("(150){4},,,,,,,,4$<8[0.4##0.4],,8,E");
        var motion = Assert.Single(CreateMotions(chart, CancellationToken.None), m => m.Note.Kind == NoteKind.Slide);
        var frames = ContactFrames(motion.Points, motion.Channel, shift);
        var slideChart = chart with { Notes = [motion.Note with { Id = 0 }] };
        PlanAssert.CriticalPerfectReplay(slideChart, [new(HandSide.Left, frames)]);
    }

    [Fact]
    public void BentParallelSlidesCanCoverTheirNextTapsWithoutCollidingInTheCentre()
    {
        var chart = SimaiParser.ParseChart("(159){#0.471698113208}2-6[0.377358490566##1.509433962264]/3-7[0.377358490566##1.509433962264],23,E", first: 1);
        var tracks = chart.Notes.Where(n => n.Kind == NoteKind.Slide).Select(note =>
        {
            var hand = note.StartPosition == 2 ? HandSide.Right : HandSide.Left;
            var motion = Assert.IsType<ContactMotion>(CreateBentSlideMotion(chart, note, ContactProfile.Palm,
                new(hand == HandSide.Left ? -.2 : .2, 0), radialScale: .8));
            var start = chart.Notes.Single(n => n.Kind == NoteKind.Tap && !n.IsStar && n.StartPosition == note.StartPosition).Time;
            var frames = ContactFrames(motion.Points, motion.Channel, start - note.SlideStartTime, motion.Profile);
            var button = SlidePath.ButtonPosition(note.StartPosition, 1.12);
            return new HandTrack(hand, new HandFrame[] {
                new(1, button, Fingers(button, InputChannel.Button)), new(1.025, button, []), new(1.3, button, [])
            }.Concat(frames).ToArray());
        }).ToArray();
        PlanAssert.CriticalPerfectReplay(chart, tracks);
        Assert.True(new HumanMotionModel().Analyze(tracks).SatisfiesMotionConstraints);
    }

    [Theory]
    [InlineData("(120){64}3b,4/2,1/5,8h[#3.40625]/6,7$>1[0.5##3.375]<7[#2.5],E")]
    [InlineData("(120){64}3b,2/4,5/1,6h[#3.40625]/8,7$<5[0.5##3.375]>7[#2.5],E")]
    public void InsetArcKeepsPerfectJudgementWhilePassingAnOuterButtonHold(string source)
    {
        var original = SimaiParser.ParseChart(source, first: 1);
        var chart = original with { Notes = original.Notes.Where(n => n.Kind is NoteKind.Hold or NoteKind.Slide)
            .Select((note, id) => note with { Id = id }).ToArray() };
        var hold = Assert.Single(CreateMotions(chart, CancellationToken.None), m => m.Note.Kind == NoteKind.Hold);
        var slide = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Slide);
        var inset = Assert.IsType<ContactMotion>(CreateInsetSlideMotion(chart, slide, ContactProfile.Palm));
        var tracks = new HandTrack[] {
            new(HandSide.Left, ContactFrames(hold.Points, hold.Channel, 0, hold.Profile)),
            new(HandSide.Right, ContactFrames(inset.Points, inset.Channel, 0, inset.Profile)) };
        PlanAssert.CriticalPerfectReplay(chart, tracks);
        Assert.Equal(0, new HumanMotionModel().Analyze(tracks).Collisions.Count);
    }

    [Fact]
    public void ContinuousSlideOptionKeepsTheWholeNominalPathAndCanKeepTailContact()
    {
        var chart = SimaiParser.ParseChart("(150){4},,,,,,,,4$<8[0.4##0.4],,8,E");
        var clipped = Assert.Single(CreateMotions(chart, CancellationToken.None), m => m.Note.Kind == NoteKind.Slide);
        var complete = Assert.Single(CreateMotions(chart, CancellationToken.None,
            fullSlideNotes: new HashSet<int> { clipped.Note.Id }), m => m.Note.Kind == NoteKind.Slide);
        Assert.True(clipped.Points[^1].Time < clipped.Note.EndTime);
        Assert.Equal(complete.Note.SlideStartTime, complete.Points[0].Time);
        Assert.Equal(complete.Note.EndTime, complete.Points[^1].Time);
        Assert.Equal(complete.Note.SlidePath!.PointAt(0), complete.Points[0].Position);
        Assert.Equal(complete.Note.SlidePath.PointAt(1), complete.Points[^1].Position);
        var frames = ContactFrames(complete.Points, complete.Channel, 0, complete.Profile, releaseAtEnd: false);
        Assert.NotEmpty(frames[^1].Contacts);
        Assert.Empty(ContactFrames(complete.Points, complete.Channel, 0, complete.Profile)[^1].Contacts);
    }
}
