using MaiPlay.Audio;
using MaiPlay.Core;
using NAudio.Wave;

// Explicit Windows-device check, separate from ordinary unit tests. Both channels of the shared mix are muted.
var temporary = Path.Combine(Path.GetTempPath(), $"maiplay-audio-{Guid.NewGuid():N}.wav");
try
{
    using (var wav = new WaveFileWriter(temporary, new WaveFormat(44100, 16, 1)))
        wav.Write(new byte[17640], 0, 17640); // 0.2 seconds of silence.

    using var sounds = new SoundEffects { NoteVolume = 0, BreakVolume = 0, SlideVolume = 0, BreakSlideVolume = 0 };
    using var player = new AudioPlayer(sounds) { MusicVolume = 0 };
    Exception? deviceError = null;
    player.PlaybackFailed += e => deviceError = e;
    player.Load(temporary, 1.4);
    Check(Math.Abs(player.Duration - 1.4) < .001, "silence-tail duration");
    player.Play();
    Thread.Sleep(420); // Deliberately no UI updates while the device continues consuming PCM.
    double first = player.Position;
    Console.WriteLine($"Device clock after 420 ms (past WAV EOF): {first:F4} s");
    Check(first > .25 && first < .75, "device clock advances after music EOF without UI ticks");
    player.Pause();
    double paused = player.Position;
    Thread.Sleep(160);
    Check(player.Position == paused, "paused clock freezes");
    player.Play();
    Thread.Sleep(180);
    Check(player.Position > paused + .10, "resume advances from the paused output position");
    player.Restart();
    Check(player.Position == 0 && !player.IsPlaying, "restart discards buffered PCM and resets clock");
    player.Play();
    Thread.Sleep(1700);
    Check(Math.Abs(player.Position - 1.4) < .002 && !player.IsPlaying, "padded playback ends at duration");
    player.Restart(true);
    Thread.Sleep(120);
    Check(player.Position > 0 && player.Position < .5, "playing restart creates a fresh device clock");
    player.Pause();

    player.Seek(.65);
    Check(player.Position == .65 && !player.IsPlaying, "seek into padded tail keeps exact paused position");
    player.Play();
    Thread.Sleep(160);
    Check(player.Position > .74 && player.Position < 1.1, "seek resumes from output origin, not old queued PCM");
    player.Seek(.05);
    Check(player.Position == .05 && !player.IsPlaying, "backward seek clears the old device clock");
    player.Seek(player.Duration);
    Check(player.Position == player.Duration && !player.IsPlaying, "seek to EOF stays stopped");
    player.Seek(.1, true);
    Thread.Sleep(100);
    Check(player.Position > .1 && player.Position < .5, "seek away from EOF resumes normally");
    player.Pause();

    var previousContext = SynchronizationContext.Current;
    try
    {
        // A blocked UI synchronization context must never block audio completion or shutdown.
        SynchronizationContext.SetSynchronizationContext(new DeferredContext());
        using var deferred = new AudioPlayer { MusicVolume = 0 };
        deferred.Load(temporary);
        deferred.Play();
        Thread.Sleep(500);
        Check(!deferred.IsPlaying && Math.Abs(deferred.Position - deferred.Duration) < .002,
            "EOF completes with its final device position without waiting for a UI callback");
    }
    finally { SynchronizationContext.SetSynchronizationContext(previousContext); }

    player.Load(temporary, leadIn: .35);
    Check(player.StartPosition == -.35 && player.Position == -.35 && Math.Abs(player.Duration - .2) < .002,
        "lead-in starts at negative music time without changing the music end coordinate");
    player.Play();
    Thread.Sleep(120);
    Check(player.Position > -.35 && player.Position < 0, "device clock advances through negative lead-in");
    player.Pause();
    var negativePause = player.Position;
    Thread.Sleep(100);
    Check(player.Position == negativePause, "pause freezes negative time");
    player.Play();
    Thread.Sleep(330);
    Check(player.Position > 0, "resume crosses music time zero");
    player.Restart();
    Check(player.Position == -.35 && !player.IsPlaying, "restart restores negative starting position");
    player.Seek(-.15);
    Check(player.Position == -.15, "negative seek preserves music coordinates");
    player.Play();
    Thread.Sleep(230);
    Check(player.Position > 0 && player.Position < .2, "negative seek inserts only remaining lead-in silence");
    player.Restart();
    player.Play();
    Thread.Sleep(750);
    Check(!player.IsPlaying && Math.Abs(player.Position - .2) < .002, "lead-in ends at original music end time");

    foreach (var rate in new[] { .25, .5, .75, 1, 1.25, 1.5, 2 })
    {
        player.Load(temporary, minimumDuration: 3, leadIn: .3);
        player.PlaybackRate = rate;
        player.Play();
        Thread.Sleep(400);
        player.Pause();
        var advanced = player.Position - player.StartPosition;
        Check(Math.Abs(advanced - .4 * rate) < .12 * rate + .02,
            $"{rate}x device clock advances in chart seconds through lead-in and silence tail ({advanced:F4}s)");
        var ratePause = player.Position;
        player.PlaybackRate = rate == 1 ? 2 : 1;
        Check(player.Position == ratePause && !player.IsPlaying, "changing rate while paused preserves the exact chart position");
        for (var frame = 1; frame <= 6; frame++)
        {
            player.Seek(ratePause + frame / 60d);
            Check(!player.IsPlaying && Math.Abs(player.Position - ratePause - frame / 60d) < 1e-9,
                "frame seek stays paused and is independent of playback rate");
        }
        player.Seek(ratePause);
        Check(player.Position == ratePause, "backward frame seek returns to the original chart position");
    }
    player.Load(temporary, minimumDuration: 3);
    player.PlaybackRate = .5;
    player.Play();
    Thread.Sleep(160);
    var beforeRateChange = player.Position;
    player.PlaybackRate = 2;
    var afterRateChange = player.Position;
    Check(player.IsPlaying && afterRateChange >= beforeRateChange && afterRateChange < beforeRateChange + .12,
        "live rate change preserves position and resumes playback");
    Thread.Sleep(300);
    Check(player.Position > afterRateChange + .35 && player.Position < afterRateChange + .85,
        "live rate change uses the new device-to-chart clock ratio");
    player.Pause();
    player.Load(temporary, minimumDuration: .7, leadIn: .3);
    player.Play();
    Thread.Sleep(180);
    Check(player.IsPlaying && player.Position < player.Duration, "2x resampling does not end prematurely");
    Thread.Sleep(500);
    Check(!player.IsPlaying && player.Position == .7, "2x playback ends at the original chart endpoint");
    player.PlaybackRate = 1;

    var defaultSfx = MaiPlay.AppSettings.AssetDirectory("SFX");
    if (Directory.Exists(defaultSfx)) sounds.LoadDirectory(defaultSfx);
    var hold = new ChartNote { Id = 1, Kind = NoteKind.TouchHold };
    sounds.Schedule([new(PlaybackEventKind.Started, hold, 0), new(PlaybackEventKind.Perfect, hold, 1)]);
    player.Load(temporary, 1.4);
    player.Seek(.3, true);
    Thread.Sleep(130);
    player.Pause();
    player.Play();
    Thread.Sleep(120);
    Check(player.Position > .45, "shared music and TouchHold playback after seek and pause");

    player.Pause();
    sounds.Enabled = false;
    var mutedAt = player.Position;
    player.Play();
    Thread.Sleep(180);
    Check(player.Position > mutedAt + .08, "changing the paused mix rebuilds queued audio and resumes");
    player.Pause();
    sounds.Enabled = true;
    player.Restart(true);
    player.Pause();
    player.Play();
    Thread.Sleep(210);
    Check(player.Position > .1, "pause during initial prefill does not stall resume");

    // Exercise immediately queued and paused workers.
    for (int i = 0; i < 20; i++)
    {
        player.Restart(true);
        if (i % 2 == 0) player.Pause();
        else Thread.Yield();
    }
    player.Restart();
    Check(deviceError == null, "rapid reset and restart wait for the native playback worker before freeing buffers");

    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--sfx")
        {
            var missing = sounds.LoadDirectory(args[++i]);
            Console.WriteLine($"SFX imported; missing ({missing.Count}): {string.Join(", ", missing)}");
            sounds.Schedule(Enumerable.Range(0, 48).Select(hit => new PlaybackEvent(PlaybackEventKind.Perfect,
                new ChartNote { Id = hit, Kind = NoteKind.Tap, IsBreak = hit % 8 == 0 }, hit * .06)));
            player.Load(temporary, 3.2);
            player.Play();
            Thread.Sleep(3000);
            player.Pause();
            Check(player.Position > 2.85, "dense effects follow the device without UI ticks");
            Check(deviceError == null, "imported dense effects play and stop without asynchronous device errors");
        }
        else
        {
            player.Load(args[i]);
            Check(player.Duration > 0 && player.Position == 0, $"decode and zero starting position: {args[i]}");
            Console.WriteLine($"Duration: {player.Duration:F3} s");
            player.Play();
            Thread.Sleep(120);
            Check(player.Position > 0, "decoded music advances on the device clock");
            player.Pause();
        }
    }
    Check(deviceError == null, $"no asynchronous device errors: {deviceError?.Message}");
    Console.WriteLine("Audio smoke passed. This checks device timing and decoding, not audible loudspeaker output.");
}
finally { File.Delete(temporary); }

static void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException($"FAIL: {name}");
    Console.WriteLine($"PASS: {name}");
}

sealed class DeferredContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object? state) { }
}
