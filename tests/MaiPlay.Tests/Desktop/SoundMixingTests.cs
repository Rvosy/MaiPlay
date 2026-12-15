using MaiPlay.Audio;
using MaiPlay.Core;
using NAudio.Wave;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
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

    [Theory]
    [InlineData(.25)]
    [InlineData(1)]
    [InlineData(2)]
    public void FrameTimeSmoothsDeviceStepsWithoutRunningAhead(double rate)
    {
        var clock = new FrameClock();
        var last = clock.Sample(0, 0, rate, .01);
        for (int i = 1; i <= 120; i++)
        {
            var now = i / 120d;
            var played = Math.Floor(now * 100) * .01 * rate;
            var frame = clock.Sample(played, now, rate, .01);
            Assert.InRange(frame, played - .01 * rate, played);
            if (i > 6) Assert.Equal(rate / 120, frame - last, 8);
            last = frame;
        }
        Assert.Equal(rate, clock.Sample(rate, 1.5, rate, .01));
        Assert.InRange(clock.Sample(2 * rate, 1.51, rate, .01), 1.99 * rate, 2 * rate);
    }

    [Fact]
    public void PhysicalButtonSoundFollowsPressEdgesEvenWithoutJudgements()
    {
        InputEvent[] input = [
            new(.1, InputChannel.Touch, "A1", true),
            new(.3, InputChannel.Button, "1", true, "left"),
            new(.5, InputChannel.Button, "1", true, "right"),
            new(.6, InputChannel.Button, "1", false, "left"),
            new(.7, InputChannel.Button, "1", false, "right"),
            new(.9, InputChannel.Button, "1", true, "left")
        ];
        var session = new PlaybackSession(SimaiParser.ParseChart("(120){4}1,E", first: 2), PlayMode.Algorithm, input);
        using var bank = new SoundEffects { NoteVolume = 0, ButtonVolume = 1 };
        bank.ScheduleReplay(session, new Rendering.ButtonMotion(input).Presses);
        var samples = new float[96000];
        Mix(bank).Read(samples, 0, samples.Length);
        Assert.All(samples[..28800], x => Assert.Equal(0f, x));
        Assert.Contains(samples[28800..29760], x => Math.Abs(x) > .1f);
        Assert.All(samples[43200..86400], x => Assert.Equal(0f, x));
        Assert.Contains(samples[86400..], x => Math.Abs(x) > .1f);
        Assert.False(samples.AsSpan(28800, 9600).SequenceEqual(samples.AsSpan(86400)));
    }

    [Fact]
    public void SweepContinuationsUseLighterClipsOnlyWhenTheHandGlides()
    {
        var chart = SimaiParser.ParseChart("(150){16}8,1,2,,,2,1,8,E", first: .1);
        var frames = HumanPlanner.ShortSweep(chart.Notes.Take(3).ToArray())
            .Concat(HumanPlanner.ShortSweep(chart.Notes.Skip(3).ToArray())).ToArray();
        var replay = new HandReplay([new HandTrack(HandSide.Right, frames)]);
        var motion = new Rendering.ButtonMotion(replay.Events, replay);
        var presses = motion.Presses.OrderBy(p => p.Time).ToArray();
        Assert.Equal([false, true, true, false, true, true], presses.Select(p => p.Sweep));
        Assert.DoesNotContain(new Rendering.ButtonMotion(replay.Events).Presses, p => p.Sweep);

        using var bank = new SoundEffects { ButtonVolume = 1, NoteVolume = 0 };
        bank.ScheduleReplay(new PlaybackSession(chart, PlayMode.Algorithm, replay.Events), presses);
        for (int i = 0; i < presses.Length; i++)
        {
            var data = new float[960];
            Mix(bank, presses[i].Time).Read(data, 0, data.Length);
            var expected = (presses[i].Sweep ? ButtonStrike.Sweeps : ButtonStrike.Clips)[i];
            Assert.Equal(expected[..data.Length], data);
            Assert.True(ButtonStrike.Sweeps[i].Max(Math.Abs) < ButtonStrike.Clips[i].Max(Math.Abs));
        }
    }

    [Fact]
    public void AutoButtonSoundUsesHeadsOnlyAndRespectsVolumeMuteAndSeek()
    {
        var chart = SimaiParser.ParseChart("(120){4}1h[4:1],C,2-4[4:1],E", first: 0);
        using var bank = new SoundEffects { ButtonVolume = 1 };
        bank.ScheduleReplay(new PlaybackSession(chart, PlayMode.AutoPlay), []);
        float[] Read(double time, bool seeking = false)
        {
            var data = new float[4800];
            Mix(bank, time, seeking: seeking).Read(data, 0, data.Length);
            return data;
        }
        var peak = Read(0).Max(Math.Abs);
        Assert.True(peak > .5);
        Assert.Equal(0f, Read(.5).Max(Math.Abs));
        Assert.True(Read(1).Max(Math.Abs) > .5);
        Assert.Equal(0f, Read(1, true).Max(Math.Abs));
        Assert.Equal(0f, Read(1.5).Max(Math.Abs));
        bank.ButtonVolume = .25f;
        Assert.Equal(peak / 4, Read(0).Max(Math.Abs), 6);
        bank.Enabled = false;
        Assert.Equal(0f, Read(0).Max(Math.Abs));
    }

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

    [Theory]
    [InlineData(AchievementGrade.Perfect)]
    [InlineData(AchievementGrade.FastPerfect3rd)]
    [InlineData(AchievementGrade.LateGreat)]
    [InlineData(AchievementGrade.FastGood)]
    public void BundledBankPlaysTapAudioForEachGrade(AchievementGrade grade)
    {
        var path = AppSettings.AssetDirectory("SFX");
        using var sounds = new SoundEffects();
        Assert.Empty(sounds.LoadDirectory(path));
        sounds.Schedule([Tap(0) with { Kind = PlaybackEvent.KindFor(grade), Grade = grade }]);
        var buffer = new float[4410];
        Mix(sounds).Read(buffer, 0, buffer.Length);
        Assert.Contains(buffer, sample => Math.Abs(sample) > .01f);
    }

    [Theory]
    [InlineData(PlayMode.Algorithm)]
    [InlineData(PlayMode.AutoPlay)]
    public void SingleAndSharedStarHeadsPlayOneFullTapOnHit(PlayMode mode)
    {
        // 内屏命中星头的同一帧也可能推进滑轨。只加载 Tap 采样，单独核对击打声。
        WithBank(bank =>
        {
            float[] Hit(string source)
            {
                var chart = SimaiParser.ParseChart($"(120){{4}}{source},,,E", first: 1);
                InputEvent[] input = [new(1, InputChannel.Touch, "A1", true), new(1.05, InputChannel.Touch, "A1", false)];
                bank.ScheduleReplay(new PlaybackSession(chart, mode, mode == PlayMode.Algorithm ? input : []), []);
                var samples = new float[4800];
                Mix(bank, 1).Read(samples, 0, samples.Length);
                return samples;
            }
            var tap = Hit("1");
            Assert.Contains(tap, s => Math.Abs(s) > .01f);
            Assert.Equal(tap, Hit("1-4[4:1]"));
            Assert.Equal(tap, Hit("1-4[4:1]*-6[4:1]"));
            Assert.Equal(tap, Hit("1w5[4:1]"));
            Assert.All(Hit("1?-4[4:1]"), s => Assert.Equal(0f, s));
        });
    }

    [Fact]
    public void BundledBreakSlideWithoutTheExtraLayerSoundsExactlyLikeAnOrdinarySlide()
    {
        using var bank = new SoundEffects { NoteVolume = 0, BreakVolume = 0 };
        Assert.Empty(bank.LoadDirectory(AppSettings.AssetDirectory("SFX")));
        var slide = new PlaybackEvent(PlaybackEventKind.Started, new ChartNote { Kind = NoteKind.Slide }, 0);
        var special = slide with { Note = slide.Note with { IsBreak = true } };
        float[] Read(PlaybackEvent hit, float normal, float extra)
        {
            bank.SlideVolume = normal;
            bank.BreakSlideVolume = extra;
            bank.Schedule([hit]);
            var buffer = new float[SoundEffects.Format.SampleRate * 2 * 4];
            Mix(bank).Read(buffer, 0, buffer.Length);
            return buffer;
        }
        var ordinary = Read(slide, .25f, 0);
        Assert.True(ordinary.Max(Math.Abs) > .01f);
        Assert.Equal(ordinary, Read(special, .25f, 0));
        var layer = Read(special, 0, .25f);
        Assert.True(layer.Max(Math.Abs) > .01f);
        // 内置绝赞层先结束，末段不应残留另一份普通滑轨。
        var tail = (int)(3.2 * SoundEffects.Format.SampleRate) * 2;
        Assert.True(ordinary[tail..].Max(Math.Abs) > .0001f);
        Assert.True(layer[tail..].Max(Math.Abs) < .00001f);
        var finish = special with { Kind = PlaybackEventKind.Perfect };
        Assert.True(Read(finish, 0, .25f).Max(Math.Abs) > .01f);
        bank.BreakVolume = 1;
        Assert.Equal(0f, Read(finish, 1, 0).Max(Math.Abs));
    }

    [Fact]
    public void StarHeadsAndBothSlideLayersHaveIndependentLiveVolumes()
    {
        WithBank(sounds =>
        {
            sounds.NoteVolume = .25f;
            sounds.BreakVolume = .20f;
            sounds.SlideVolume = .10f;
            sounds.BreakSlideVolume = .05f;
            var head = Tap(0) with { Note = new ChartNote { Kind = NoteKind.Tap, IsStar = true } };
            var slide = new PlaybackEvent(PlaybackEventKind.Started, new ChartNote { Kind = NoteKind.Slide }, 0);
            var breakSlide = slide with { Note = slide.Note with { IsBreak = true } };
            var tail = breakSlide with { Kind = PlaybackEventKind.Perfect };
            var breakTap = Tap(0) with { Note = new ChartNote { Kind = NoteKind.Tap, IsBreak = true } };

            void Check(float gain, params PlaybackEvent[] events)
            {
                sounds.Schedule(events);
                var buffer = new float[2];
                sounds.Mix(new ConstantMusic(.1f), 0, 1, false).Read(buffer, 0, buffer.Length);
                Assert.Equal(.1f + .9f * gain, buffer[0], 5);
                Assert.Equal(.1f + .45f * gain, buffer[1], 5);
            }

            Check(.25f, head, head);
            Check(.35f, head, slide);
            Check(.10f, slide, slide);
            Check(.15f, breakSlide);
            Check(.15f, breakSlide, slide);
            Check(.05f, tail);
            Check(.25f, head, Tap(0));
            Check(.40f, breakTap);
            Check(.40f, breakTap with { Note = breakTap.Note with { IsStar = true } });
            Check(.45f, tail, breakTap);
            sounds.Schedule([breakSlide]);
            var mix = Mix(sounds);
            var frame = new float[2];
            foreach (var (normal, extra) in new[] { (.1f, 0f), (0f, .3f), (0f, 0f) })
            {
                sounds.SlideVolume = normal;
                sounds.BreakSlideVolume = extra;
                mix.Read(frame, 0, 2);
                Assert.Equal(.9f * (normal + extra), frame[0], 5);
            }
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
    public void MistakeLaughFollowsFinalGradesAndDoesNotReplayOnSeek()
    {
        using var bank = new SoundEffects { NoteVolume = 1 };
        bank.LoadMistakeLaugh(Path.Combine(AppContext.BaseDirectory, "Assets", "Laugh.ogg"));
        var note = new ChartNote { Kind = NoteKind.Tap };
        const int startFrame = 4800, laughFrames = 72000;
        var buffer = new float[(startFrame + laughFrames + 960) * 2];
        foreach (var grade in Enum.GetValues<AchievementGrade>())
        {
            var kind = PlaybackEvent.KindFor(grade);
            bank.Schedule([new(kind, note, .1) { Grade = grade }]);
            Mix(bank).Read(buffer, 0, buffer.Length);
            if (kind == PlaybackEventKind.Perfect)
                Assert.True(buffer.All(v => v == 0));
            else
            {
                Assert.True(buffer.AsSpan(0, startFrame * 2).IndexOfAnyExcept(0f) < 0);
                Assert.Contains(buffer[((startFrame + laughFrames - 4800) * 2)..], v => Math.Abs(v) > .01f);
                Assert.True(buffer.AsSpan((startFrame + laughFrames) * 2).IndexOfAnyExcept(0f) < 0);
            }
        }

        bank.Schedule([new(PlaybackEventKind.Miss, note, .1)]);
        Assert.Equal(3.1, bank.LastLaughEnd(2), 6);
        Mix(bank, .1, seeking: true).Read(buffer, 0, buffer.Length);
        Assert.True(buffer.All(v => v == 0));
        bank.Enabled = false;
        Mix(bank).Read(buffer, 0, buffer.Length);
        Assert.True(buffer.All(v => v == 0));
        bank.Schedule([Tap(0)]);
        Assert.Equal(0, bank.LastLaughEnd(2));
    }

    [Theory]
    [InlineData(.5)]
    [InlineData(1)]
    [InlineData(2)]
    public void ClusteredMissesShareOneLaughAtAnyPlaybackRate(double rate)
    {
        using var bank = new SoundEffects();
        bank.LoadMistakeLaugh(Path.Combine(AppContext.BaseDirectory, "Assets", "Laugh.ogg"));
        var miss = new PlaybackEvent(PlaybackEventKind.Miss, new ChartNote(), 0);
        var reference = new float[72000 * 2];
        bank.Schedule([miss]);
        Mix(bank).Read(reference, 0, reference.Length);
        Assert.Contains(reference, v => Math.Abs(v) > .01f);

        bank.Schedule([miss, miss, miss with { Time = rate }, miss with { Time = 1.5 * rate }]);
        var actual = new float[reference.Length * 2];
        var mix = Mix(bank, rate: rate);
        for (int i = 0; i < actual.Length; i += 1024)
            mix.Read(actual, i, Math.Min(1024, actual.Length - i));
        Assert.True(reference.AsSpan().SequenceEqual(actual.AsSpan(0, reference.Length)));
        Assert.True(reference.AsSpan().SequenceEqual(actual.AsSpan(reference.Length)));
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
        using var folder = new TemporaryDirectory();
        var directory = folder.Path;
        using (var writer = new WaveFileWriter(Path.Combine(directory, "tap_perfect.wav"),
                   WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
            for (var i = 0; i < 48000; i++) { writer.WriteSample(.9f); writer.WriteSample(.45f); }
        foreach (var name in extraClips.Append("touch_Hold_riser.wav"))
            File.Copy(Path.Combine(directory, "tap_perfect.wav"), Path.Combine(directory, name));
        using var sounds = new SoundEffects { NoteVolume = .65f };
        sounds.LoadDirectory(directory);
        check(sounds);
    }
}
