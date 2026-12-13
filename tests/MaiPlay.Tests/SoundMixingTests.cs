using MaiPlay.Audio;
using MaiPlay.Core;
using NAudio.Wave;

namespace MaiPlay.Tests;

public sealed class SoundMixingTests
{
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(.5, 40, 1.02)]
    [InlineData(2, -40, .92)]
    [InlineData(1, -2000, -.5)]
    [InlineData(1, 2000, 2)]
    public void DisplayCalibrationUsesRealMillisecondsAndClampsToSong(double rate, int ms, double expected)
        => Assert.Equal(expected, MainWindow.DisplayTime(1, rate, ms, -.5, 2), 8);

    [Fact]
    public void MissingSamplesNeverGenerateSubstituteSounds()
    {
        WithBank(sounds =>
        {
            sounds.Schedule([
                new(PlaybackEventKind.Perfect, new ChartNote { Kind = NoteKind.Tap, IsBreak = true }, 0),
                new(PlaybackEventKind.Perfect, new ChartNote { Kind = NoteKind.Touch }, 0)
            ]);
            var buffer = new float[4410];
            Mix(sounds).Read(buffer, 0, buffer.Length);
            Assert.True(buffer.All(sample => sample == 0));
        });
    }

    [Fact]
    public void BundledWoodblockBankDecodesAndProducesTapAudio()
    {
        var path = AppSettings.AssetDirectory("SFX");
        using var sounds = new SoundEffects();
        Assert.Empty(sounds.LoadDirectory(path));
        sounds.Schedule([Tap(0)]);
        var buffer = new float[4410];
        Mix(sounds).Read(buffer, 0, buffer.Length);
        Assert.Contains(buffer, sample => Math.Abs(sample) > .01f);
    }

    [Fact]
    public void StarHeadSlideAndBreakTailMixAtHalfVolumeWithoutChangingOrdinaryHits()
    {
        WithBank(sounds =>
        {
            sounds.Volume = .25f;
            var head = Tap(0) with { Note = new ChartNote { Kind = NoteKind.Tap, IsStar = true } };
            var slide = new PlaybackEvent(PlaybackEventKind.Started, new ChartNote { Kind = NoteKind.Slide }, 0);
            var breakSlide = slide with { Note = slide.Note with { IsBreak = true } };
            var tail = breakSlide with { Kind = PlaybackEventKind.Perfect };
            var breakTap = Tap(0) with { Note = new ChartNote { Kind = NoteKind.Tap, IsBreak = true } };

            void Check(float voices, params PlaybackEvent[] events)
            {
                sounds.Schedule(events);
                var buffer = new float[2];
                sounds.Mix(new ConstantMusic(.1f), 0, 1, false).Read(buffer, 0, buffer.Length);
                Assert.Equal(.1f + .9f * sounds.Volume * voices, buffer[0], 5);
                Assert.Equal(.1f + .45f * sounds.Volume * voices, buffer[1], 5);
            }

            Check(.5f, head);
            Check(.5f, slide, slide);
            Check(.5f, breakSlide);
            Check(1f, tail); // 滑尾和 Break 各半份。
            Check(1f, Tap(0));
            Check(1f, head, Tap(0));
            Check(1f, Tap(0), head);
            Check(2f, breakTap);
            Check(2.5f, tail, breakTap);
        }, "slide.wav", "slide_break_start.wav", "slide_break_slide.wav", "break.wav", "break_tap.wav");
    }

    [Fact]
    public void OverlappingImportedEffectsStayWithinPcmRangeAndPreserveStereoBalance()
    {
        WithBank(sounds =>
        {
            var buffer = new float[1920];
            sounds.Schedule([Tap(0), Tap(.01)]);
            Mix(sounds).Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
            Assert.Equal(.585f, buffer[958], 5);
            Assert.InRange(buffer[960], .97f, .980001f);
            Assert.All(buffer, sample => Assert.InRange(sample, -.980001f, .980001f));
            for (var i = 0; i < buffer.Length; i += 2)
                Assert.Equal(buffer[i] * .5f, buffer[i + 1], 5);
        });
    }

    [Fact]
    public void SimultaneousTapsCoalesceAndResetRestoresUnattenuatedNextHit()
    {
        WithBank(sounds =>
        {
            var buffer = new float[1920];
            sounds.Schedule([Tap(0), Tap(0), Tap(.01)]);
            Mix(sounds).Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
            Assert.InRange(buffer[960], .97f, .980001f);
            Mix(sounds).Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
        });
    }

    [Fact]
    public void GainRecoversAfterDenseNotesRatherThanPermanentlyReducingVolume()
    {
        WithBank(sounds =>
        {
            var buffer = new float[1920];
            sounds.Schedule([Tap(0), Tap(.01), Tap(.02), Tap(.03), Tap(2)]);
            var mix = Mix(sounds);
            for (var i = 0; i <= 100; i++) mix.Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 4);
        });
    }

    [Theory]
    [InlineData(.5, 1920)]
    [InlineData(1, 960)]
    [InlineData(2, 480)]
    public void HitSharesMusicFrameAcrossReadBoundariesAndKeepsOriginalLength(double rate, int frame)
    {
        WithBank(sounds =>
        {
            sounds.Schedule([Tap(.01)]);
            var mix = Mix(sounds, -.01, rate);
            var buffer = new float[2 * (frame + 48001)];
            for (int offset = 0; offset < buffer.Length; offset += 514)
                mix.Read(buffer, offset, Math.Min(514, buffer.Length - offset));
            Assert.Equal(0, buffer[2 * frame - 1]);
            Assert.Equal(.585f, buffer[2 * frame], 5);
            Assert.Equal(.585f, buffer[2 * (frame + 47999)], 5);
            Assert.Equal(0, buffer[2 * (frame + 48000)]);
        });
    }

    [Fact]
    public void SeekRestoresOnlyActiveRiserAndStopsAtRelease()
    {
        WithBank(sounds =>
        {
            var hold = new ChartNote { Kind = NoteKind.TouchHold };
            sounds.Schedule([new(PlaybackEventKind.Held, hold, 0), Tap(.01),
                new(PlaybackEventKind.Released, hold, .02)]);
            var buffer = new float[1920];
            Mix(sounds, .01, seeking: true).Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
            Assert.Equal(.585f, buffer[958], 5);
            Assert.Equal(0, buffer[960]);
            Mix(sounds, .03, seeking: true).Read(buffer, 0, buffer.Length);
            Assert.All(buffer, sample => Assert.Equal(0, sample));
        });
    }

    [Fact]
    public void LimiterProtectsCombinedMusicAndEffects()
    {
        WithBank(sounds =>
        {
            sounds.Schedule([Tap(0)]);
            var buffer = new float[4];
            sounds.Mix(new ConstantMusic(.8f), 0, 1, false).Read(buffer, 0, 4);
            Assert.Equal(.98f, buffer[0], 5);
            sounds.Enabled = false;
            sounds.Mix(new ConstantMusic(.8f), 0, 1, false).Read(buffer, 0, 4);
            Assert.Equal(.8f, buffer[0], 5);
        });
    }

    private sealed class ConstantMusic(float value) : ISampleProvider
    {
        public WaveFormat WaveFormat => SoundEffects.Format;
        public int Read(float[] buffer, int offset, int count)
        {
            Array.Fill(buffer, value, offset, count);
            return count;
        }
    }

    private static ISampleProvider Mix(SoundEffects bank, double origin = 0, double rate = 1, bool seeking = false)
        => bank.Mix(new ConstantMusic(0), origin, rate, seeking);

    private static PlaybackEvent Tap(double time) => new(PlaybackEventKind.Perfect,
        new ChartNote { Kind = NoteKind.Tap }, time);

    private static void WithBank(Action<SoundEffects> check, params string[] extraClips)
    {
        var directory = Path.Combine(Path.GetTempPath(), "MaiPlay-sound-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using (var writer = new WaveFileWriter(Path.Combine(directory, "tap_perfect.wav"),
                       WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
                for (var i = 0; i < 48000; i++) { writer.WriteSample(.9f); writer.WriteSample(.45f); }
            foreach (var name in extraClips.Append("touch_Hold_riser.wav"))
                File.Copy(Path.Combine(directory, "tap_perfect.wav"), Path.Combine(directory, name));
            using var sounds = new SoundEffects { Volume = .65f };
            sounds.LoadDirectory(directory);
            check(sounds);
        }
        finally { Directory.Delete(directory, true); }
    }
}
