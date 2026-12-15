using MaiPlay.Core;
using MaiPlay.Audio;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
public sealed class AllPerfectTests
{
    [Fact]
    public void TitleTriggersThreePairedStrikesThenImmediateTurn()
    {
        var buttons = AllPerfect.Taps.Buttons;
        var presses = buttons.Presses.OrderBy(p => p.Time).ToArray();
        Assert.Equal([0, 0, .125, .125, .25, .25], presses.Select(p => p.Time));
        Assert.Equal([3, 6, 3, 6, 3, 6], presses.Select(p => p.Button));
        Assert.Equal(presses[^1].Time + .03, AllPerfect.TurnStart(true), 7);
        Assert.Equal(AllPerfect.TitleDuration, AllPerfect.TurnStart(false));
        var ready = new PlayerMotion(new HandReplay([])).At(0);
        foreach (var time in new[] { 0, .125, .25 })
        {
            var hit = AllPerfect.Taps.Pose(ready, time + .02, true);
            Assert.Equal(1, hit.Left.Button);
            Assert.Equal(1, hit.Right.Button);
            Assert.True(hit.Left.Palm.X < 0 && hit.Right.Palm.X > 0);
            Assert.False(PlayerMotion.Overlap(hit));
            foreach (var key in new[] { 3, 6 })
            {
                Assert.True(buttons.At(key - 1, time + .03) > .8);
                Assert.True(Math.Abs(buttons.At(key - 1, time + .12)) < .05);
            }
        }
        Assert.Equal(ready, AllPerfect.Taps.Pose(ready, -.3, true));
        var approach = AllPerfect.Taps.Pose(ready, -.01, true);
        var first = AllPerfect.Taps.Pose(ready, 0, true);
        Assert.Equal(1, first.Left.Button);
        Assert.Equal(1, first.Right.Button);
        Assert.True((first.Left.Palm - approach.Left.Palm).Length() < .05f);
        Assert.True((first.Right.Palm - approach.Right.Palm).Length() < .05f);
        Assert.Equal(ready, AllPerfect.Taps.Pose(ready, 1.5, false));
        Assert.NotEqual(ready, AllPerfect.Taps.Pose(ready, 1.5, true));
    }

    [Fact]
    public void CelebrationSoundsOnlyAtTheThreeBeatsAndUsesButtonVolume()
    {
        using var bank = new SoundEffects { NoteVolume = 0, ButtonVolume = 1 };
        float[] Mix()
        {
            var mix = bank.CelebrationMix(AllPerfect.Taps.Buttons.Presses);
            var samples = new float[2 * 48000 * 2];
            int n = mix.Read(samples, 0, samples.Length);
            Assert.InRange(n, 24000 + 960, 48000);
            return samples;
        }
        var sound = Mix();
        foreach (int start in new[] { 0, 12000, 24000 })
        {
            // 前一拍的余响还在，检查每次触底都能听见新的瞬态。
            var attack = sound[start..(start + 960)].Max(Math.Abs);
            Assert.True(attack > .1f);
            if (start > 0) Assert.True(attack > sound[(start - 960)..start].Max(Math.Abs));
        }
        Assert.Equal(0, sound[48000..].Max(Math.Abs));
        bank.ButtonVolume = 0;
        Assert.Equal(0, Mix().Max(Math.Abs));
    }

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
