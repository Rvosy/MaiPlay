using MaiPlay.Audio;
using MaiPlay.Core;
using NAudio.Wave;

namespace MaiPlay.Tests;

public sealed class SoundMixingTests
{
    [Fact]
    public void MissingSamplesNeverGenerateSubstituteSounds()
    {
        WithBank(sounds =>
        {
            sounds.Handle([
                new(PlaybackEventKind.Started, new ChartNote { Kind = NoteKind.TouchHold }, 0) { TimingKind = "hold-head" },
                new(PlaybackEventKind.Perfect, new ChartNote { Kind = NoteKind.Touch }, 0)
            ]);
            var buffer = new float[4410];
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.True(buffer.All(sample => sample == 0));
        });
    }

    [Fact]
    public void LocalMajdataBankDecodesAndProducesTapAudio()
    {
        var path = AppSettings.AssetDirectory("SFX");
        if (!Directory.Exists(path)) return;
        using var sounds = new SoundEffects();
        Assert.Empty(sounds.LoadDirectory(path));
        sounds.Handle([Tap(0)]);
        var buffer = new float[4410];
        sounds.OutputSamples.Read(buffer, 0, buffer.Length);
        Assert.Contains(buffer, sample => Math.Abs(sample) > .01f);
    }

    [Fact]
    public void OverlappingImportedEffectsStayWithinPcmRangeAndPreserveStereoBalance()
    {
        WithBank(sounds =>
        {
            var buffer = new float[882];
            sounds.Handle([Tap(0)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
            sounds.Handle([Tap(.01)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.All(buffer, sample => Assert.InRange(sample, -.980001f, .980001f));
            Assert.InRange(buffer[0], .97f, .980001f);
            for (var i = 0; i < buffer.Length; i += 2)
                Assert.Equal(buffer[i] * .5f, buffer[i + 1], 5);
        });
    }

    [Fact]
    public void SimultaneousTapsCoalesceAndResetRestoresUnattenuatedNextHit()
    {
        WithBank(sounds =>
        {
            var buffer = new float[882];
            sounds.Handle([Tap(0), Tap(0)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
            sounds.Handle([Tap(.01)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            sounds.Reset();
            sounds.Handle([Tap(1)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 5);
        });
    }

    [Fact]
    public void GainRecoversAfterDenseNotesRatherThanPermanentlyReducingVolume()
    {
        WithBank(sounds =>
        {
            var buffer = new float[882];
            sounds.Handle([Tap(0), Tap(.01), Tap(.02), Tap(.03)]);
            for (var i = 0; i < 150; i++) sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            sounds.Handle([Tap(2)]);
            sounds.OutputSamples.Read(buffer, 0, buffer.Length);
            Assert.Equal(.585f, buffer[0], 4);
        });
    }

    private static PlaybackEvent Tap(double time) => new(PlaybackEventKind.Perfect,
        new ChartNote { Kind = NoteKind.Tap }, time);

    private static void WithBank(Action<SoundEffects> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "MaiPlay-sound-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            using (var writer = new WaveFileWriter(Path.Combine(directory, "tap_perfect.wav"),
                       WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)))
                for (var i = 0; i < 44100; i++) { writer.WriteSample(.9f); writer.WriteSample(.45f); }
            using var sounds = new SoundEffects { Volume = .65f };
            sounds.LoadDirectory(directory);
            check(sounds);
        }
        finally { Directory.Delete(directory, true); }
    }
}
