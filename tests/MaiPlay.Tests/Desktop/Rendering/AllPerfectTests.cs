using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
public sealed class AllPerfectTests
{
    [Fact]
    public void AllPerfectRequiresEveryNoteToFinishWithoutGreatGoodOrMiss()
    {
        var chart = SimaiParser.LoadSong(TestFiles.Sample("HandReplay")).Charts.Single();
        var session = new PlaybackSession(chart, PlayMode.AutoPlay);
        Assert.False(AllPerfect.Achieved(session));
        session.Advance(session.FinishTime);
        Assert.True(AllPerfect.Achieved(session));
        var missed = new PlaybackSession(chart, PlayMode.Algorithm);
        missed.Advance(missed.FinishTime);
        Assert.False(AllPerfect.Achieved(missed));
    }

    [Fact]
    public void AllPerfectFollowsLastNoteEndOnceEvenWithLongOutro()
    {
        var chart = SimaiParser.LoadSong(TestFiles.Sample("HandReplay")).Charts.Single();
        var slide = chart.Notes.First(n => n.Kind == NoteKind.Slide) with { Id = 0 };
        var tap = new ChartNote { Id = 1, Kind = NoteKind.Tap, Time = slide.EndTime - .1 };
        var session = new PlaybackSession(chart with { Notes = [slide, tap], Duration = slide.EndTime + 45 }, PlayMode.AutoPlay);
        Assert.Null(AllPerfect.Schedule(session, session.Advance(tap.Time)));
        Assert.Equal(slide.EndTime + .3, AllPerfect.Schedule(session, session.Advance(slide.EndTime)));
        Assert.Null(AllPerfect.Schedule(session, session.Advance(session.FinishTime)));
        session.Seek(slide.EndTime + 1);
        Assert.Null(AllPerfect.Schedule(session, session.Advance(session.FinishTime)));
    }
}
