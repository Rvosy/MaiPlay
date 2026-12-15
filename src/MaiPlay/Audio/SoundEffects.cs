using MaiPlay.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaiPlay.Audio;

internal enum SoundGroup { Note, Break, Slide, BreakSlide, Button }

/// <summary>Decoded stereo clips and sample-timed replay events.</summary>
public sealed class SoundEffects : IDisposable
{
    public static readonly string[] FileNames =
    [
        "tap_perfect.wav", "tap_great.wav", "tap_good.wav", "tap_ex.wav", "break_tap.wav", "break.wav",
        "slide.wav", "slide_break_start.wav", "slide_break_slide.wav", "touch.wav", "touch_Hold_riser.wav",
        "touch_hanabi.wav", "answer.wav", "answer_clock.wav", "answer_mine.wav", "tap_miss.wav"
    ];
    internal static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    private Dictionary<string, SoundClip> _clips = [];
    private float[]? _mistakeLaugh;
    private WaveOutput? _preview;
    private WaveOutput? _celebration;
    private volatile float _noteVolume = .55f;
    private volatile float _breakVolume = .55f;
    private volatile float _slideVolume = .275f;
    private volatile float _breakSlideVolume = .275f;
    private volatile float _buttonVolume;
    private int _previewIndex;
    private Cue[] _cues = [];

    public event Action<Exception>? PlaybackFailed;
    public float NoteVolume { get => _noteVolume; set => _noteVolume = Math.Clamp(value, 0, 1); }
    public float BreakVolume { get => _breakVolume; set => _breakVolume = Math.Clamp(value, 0, 1); }
    public float SlideVolume { get => _slideVolume; set => _slideVolume = Math.Clamp(value, 0, 1); }
    public float BreakSlideVolume { get => _breakSlideVolume; set => _breakSlideVolume = Math.Clamp(value, 0, 1); }
    public float ButtonVolume { get => _buttonVolume; set => _buttonVolume = Math.Clamp(value, 0, 1); }
    public bool Enabled { get; set; } = true;

    private float VolumeFor(SoundGroup group) => !Enabled ? 0 : group switch
    {
        SoundGroup.Break => BreakVolume,
        SoundGroup.Slide => SlideVolume,
        SoundGroup.BreakSlide => BreakSlideVolume,
        SoundGroup.Button => ButtonVolume,
        _ => NoteVolume
    };

    private static string[] PreviewClips(SoundGroup group) => group switch
    {
        SoundGroup.Note => ["tap_perfect.wav"],
        SoundGroup.Break => ["break_tap.wav", "break.wav"],
        SoundGroup.Slide => ["slide.wav"],
        SoundGroup.BreakSlide => ["slide_break_start.wav"],
        _ => []
    };

    internal bool CanPreview(SoundGroup group) => VolumeFor(group) > 0 &&
        (group == SoundGroup.Button || PreviewClips(group).Any(_clips.ContainsKey));

    // 试听单独使用一个短音源，不能唤醒已暂停的混音器或持续声。
    internal void Preview(SoundGroup group)
    {
        StopPreview();
        if (!CanPreview(group)) return;
        ISampleProvider source;
        if (group == SoundGroup.Button)
        {
            var clips = ButtonStrike.Clips;
            source = new ClipVoice(new(clips[_previewIndex]));
            _previewIndex = (_previewIndex + 1) % clips.Length;
        }
        else
            source = new MixingSampleProvider(PreviewClips(group).Where(_clips.ContainsKey).Select(name => new ClipVoice(_clips[name])));
        _preview = new WaveOutput(new StereoPeakLimiter(new VolumeSampleProvider(source) { Volume = VolumeFor(group) }));
        _preview.PlaybackStopped += e => { if (e.Exception != null) PlaybackFailed?.Invoke(e.Exception); };
        _preview.Play();
    }

    internal void StopPreview()
    {
        _preview?.Dispose();
        _preview = null;
    }

    /// <returns>Missing filenames. Unavailable effects remain silent.</returns>
    public IReadOnlyList<string> LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException($"音效目录不存在：{directory}");
        var next = new Dictionary<string, SoundClip>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        int imported = 0;
        foreach (var name in FileNames)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) { missing.Add(name); continue; }
            try { next[name] = Decode(path); imported++; }
            catch (Exception e) { throw new InvalidDataException($"无法解码音效“{name}”：{e.Message}", e); }
        }
        if (imported == 0) throw new InvalidDataException("此目录未包含 Majdata 音效文件（例如 tap_perfect.wav）。");
        if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
                AppSettings.AssetDirectory("SFX"), StringComparison.OrdinalIgnoreCase))
            SeparateBundledSlideClips(next);
        _clips = next;
        return missing;
    }

    // 内置 SDEZ166 音效导出时对起滑混音和收尾差分分别做过峰值归一化。
    // 还原导出清单中的增益，起滑扣掉普通滑轨，收尾补回当时扣掉的欢呼声。
    private static void SeparateBundledSlideClips(Dictionary<string, SoundClip> clips)
    {
        Restore("slide_break_start.wav", "slide.wav", .9121536962272031f, -1);
        Restore("slide_break_slide.wav", "break.wav", .6028708133971292f, 1);

        void Restore(string target, string layer, float gain, int sign)
        {
            if (!clips.TryGetValue(target, out var mix) || !clips.TryGetValue(layer, out var source)) return;
            for (int i = 0; i < mix.Samples.Length; i++)
                mix.Samples[i] = mix.Samples[i] / gain + (i < source.Samples.Length ? sign * source.Samples[i] : 0);
        }
    }

    internal void LoadMistakeLaugh(string path)
    {
        // 保留原声开头的吸气。淡入淡出按双声道帧计算，避免在波峰截断。
        var samples = Decode(path, duration: 1.5).Samples;
        int frames = samples.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            float fade = Math.Min(1f, Math.Min(i / (.012f * Format.SampleRate),
                (frames - 1 - i) / (.09f * Format.SampleRate)));
            samples[2 * i] *= fade;
            samples[2 * i + 1] *= fade;
        }
        _mistakeLaugh = samples;
    }

    internal void ScheduleReplay(PlaybackSession session, IEnumerable<(double Time, int Button, bool Sweep)> presses)
    {
        var events = session.Advance(session.FinishTime);
        session.Reset();
        var cues = BuildCues(events);
        // Auto Play 没有实体输入，只有 Tap（含星头）与 Hold 头模拟按键。
        if (session.Mode == PlayMode.AutoPlay)
            presses = session.Chart.Notes.Where(n => n.Kind is NoteKind.Tap or NoteKind.Hold)
                .Select(n => (n.Time, n.StartPosition, false));

        AddButtonCues(cues, presses);
        _cues = cues.OrderBy(c => c.Time).ToArray();
    }

    private static void AddButtonCues(List<Cue> cues, IEnumerable<(double Time, int Button, bool Sweep)> presses)
    {
        var clips = ButtonStrike.Clips;
        int index = 0;
        foreach (var group in presses.DistinctBy(p => (p.Time, p.Button)).GroupBy(p => p.Time).OrderBy(g => g.Key))
        {
            float gain = 1 / MathF.Sqrt(group.Count());
            foreach (var press in group)
            {
                var clip = press.Sweep ? ButtonStrike.Sweeps[index] : clips[index];
                cues.Add(new(press.Time, clip, Gain: gain, Group: SoundGroup.Button));
                index = (index + 1) % clips.Length;
            }
        }
    }

    // 和结算笑声一样独立于歌曲时钟，一次编排三拍，避免按界面刷新逐次发声。
    internal ISampleProvider CelebrationMix(IEnumerable<(double Time, int Button, bool Sweep)> presses)
    {
        var cues = new List<Cue>();
        AddButtonCues(cues, presses);
        var duration = cues.Max(c => c.Time + c.Samples.Length / (2d * Format.SampleRate));
        var silence = new SilenceProvider(Format).ToSampleProvider().Take(TimeSpan.FromSeconds(duration));
        return new StereoPeakLimiter(new ReplayMix(silence, this, cues.ToArray(), 0, 1, false));
    }

    internal void PlayCelebration(IEnumerable<(double Time, int Button, bool Sweep)> presses)
    {
        StopCelebration();
        if (VolumeFor(SoundGroup.Button) == 0) return;
        _celebration = new WaveOutput(CelebrationMix(presses));
        _celebration.PlaybackStopped += e => { if (e.Exception != null) PlaybackFailed?.Invoke(e.Exception); };
        _celebration.Play();
    }

    internal void StopCelebration()
    {
        _celebration?.Dispose();
        _celebration = null;
    }

    // Every replay is deterministic. Compile the same judgement events before starting the device.
    public void Schedule(IEnumerable<PlaybackEvent> events) => _cues = BuildCues(events).ToArray();

    private List<Cue> BuildCues(IEnumerable<PlaybackEvent> events)
    {
        var cues = new List<Cue>();
        var held = new HashSet<int>();
        int riser = -1;
        foreach (var group in events.GroupBy(e => e.Time).OrderBy(g => g.Key))
        {
            var requests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in group)
            {
                if (e.Note.Kind == NoteKind.TouchHold)
                {
                    if (e.Kind is PlaybackEventKind.Started or PlaybackEventKind.Held) held.Add(e.Note.Id);
                    else if (e.Kind == PlaybackEventKind.Released || e.IsFinal) held.Remove(e.Note.Id);
                }
                requests.UnionWith(GetOneShotClips(e));
            }
            foreach (var name in requests)
            {
                if (!_clips.TryGetValue(name, out var clip)) continue;
                var channel = name switch
                {
                    "break_tap.wav" or "break.wav" => SoundGroup.Break,
                    "slide.wav" => SoundGroup.Slide,
                    "slide_break_start.wav" or "slide_break_slide.wav" => SoundGroup.BreakSlide,
                    _ => SoundGroup.Note
                };
                cues.Add(new(group.Key, clip.Samples, Group: channel));
            }
            if (_mistakeLaugh != null &&
                group.Any(e => e.Kind is PlaybackEventKind.Great or PlaybackEventKind.Good or PlaybackEventKind.Miss))
                cues.Add(new(group.Key, _mistakeLaugh, Gain: .5f, IsLaugh: true));
            if (held.Count > 0 && riser < 0 && _clips.TryGetValue("touch_Hold_riser.wav", out var sound))
            {
                riser = cues.Count;
                cues.Add(new(group.Key, sound.Samples, double.PositiveInfinity));
            }
            else if (held.Count == 0 && riser >= 0)
            {
                cues[riser] = cues[riser] with { End = group.Key };
                riser = -1;
            }
        }
        return cues;
    }

    private readonly record struct Cue(double Time, float[] Samples, double? End = null, float Gain = 1f,
        bool IsLaugh = false, SoundGroup Group = SoundGroup.Note);

    internal double LastLaughEnd(double rate)
    {
        var last = _cues.LastOrDefault(c => c.IsLaugh);
        return last.IsLaugh ? last.Time + rate * last.Samples.Length / (2 * Format.SampleRate) : 0;
    }

    internal ISampleProvider Mix(ISampleProvider music, double origin, double rate, bool seeking)
        => new StereoPeakLimiter(new ReplayMix(music, this, _cues, origin, rate, seeking));

    private sealed class ReplayMix(ISampleProvider music, SoundEffects bank, Cue[] cues,
        double origin, double rate, bool seeking) : ISampleProvider
    {
        private readonly List<(float[] Samples, long Start, long End, float Gain, SoundGroup Group)> _voices = new(16);
        private long _frame;
        private long _laughEnd;
        private int _next;
        public WaveFormat WaveFormat => Format;

        private long Frame(double time) => (long)Math.Round((time - origin) * Format.SampleRate / rate);

        public int Read(float[] buffer, int offset, int count)
        {
            int read = music.Read(buffer, offset, count);
            long until = _frame + read / 2;
            while (_next < cues.Length && Frame(cues[_next].Time) < until)
            {
                var cue = cues[_next++];
                if (cue.End == null && (cue.Time < origin || seeking && cue.Time == origin)) continue;
                long start = Math.Max(0, Frame(cue.Time));
                long end = start + cue.Samples.Length / 2;
                if (cue.IsLaugh)
                {
                    // 笑声以原速播放，连错时按输出帧去重，变速后也不会叠在一起。
                    if (start < _laughEnd) continue;
                    _laughEnd = end;
                }
                if (cue.End is double stop && double.IsFinite(stop)) end = Math.Min(end, Frame(stop));
                if (end > start) _voices.Add((cue.Samples, start, end, cue.Gain, cue.Group));
            }
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                var voice = _voices[i];
                float gain = bank.VolumeFor(voice.Group) * voice.Gain;
                long first = Math.Max(_frame, voice.Start);
                int src = (int)(first - voice.Start) * 2;
                int dest = offset + (int)(first - _frame) * 2;
                int length = (int)(Math.Min(until, voice.End) - first) * 2;
                if (gain > 0)
                    for (int j = 0; j < length; j++) buffer[dest + j] += voice.Samples[src + j] * gain;
                if (voice.End <= until) _voices.RemoveAt(i);
            }
            _frame = until;
            return read;
        }
    }

    // Adapted from MajdataPlay dc19722 NoteAudioManager, HoldDrop.End,
    // TouchHoldDrop.End, TouchDrop.PlayJudgeSFX and SlideBase.PlayJudgeSFX (GPL-3.0).
    public static IReadOnlyList<string> GetOneShotClips(PlaybackEvent e)
    {
        if (e.Grade is AchievementGrade.Miss or AchievementGrade.TooFast ||
            e.Kind is PlaybackEventKind.Held or PlaybackEventKind.Released) return [];
        var note = e.Note;
        var clips = new List<string>();
        if (e.Kind == PlaybackEventKind.Started)
        {
            if (note.Kind == NoteKind.Hold) AddTap(clips, e.Grade, note.IsBreak, note.IsEx);
            else if (note.Kind == NoteKind.Slide)
            {
                clips.Add("slide.wav");
                if (note.IsBreak) clips.Add("slide_break_start.wav");
            }
            else if (note.Kind == NoteKind.TouchHold && e.TimingKind == "ideal")
            {
                AddTap(clips, e.Grade, note.IsBreak, note.IsEx);
                if (note.IsFirework) clips.Add("touch_hanabi.wav");
            }
            return clips;
        }
        switch (note.Kind)
        {
            case NoteKind.Tap:
                AddTap(clips, e.Grade, note.IsBreak, note.IsEx);
                break;
            case NoteKind.Touch:
                if (note.IsBreak) AddTap(clips, e.Grade, true, note.IsEx);
                else clips.Add("touch.wav");
                break;
            case NoteKind.Hold:
            case NoteKind.TouchHold:
                AddTap(clips, e.Grade, false, false);
                break;
            case NoteKind.Slide when note.IsBreak && e.Grade == AchievementGrade.Perfect:
                clips.Add("slide_break_slide.wav");
                break;
        }
        if (note.IsFirework && note.Kind is NoteKind.Touch or NoteKind.TouchHold) clips.Add("touch_hanabi.wav");
        return clips;
    }

    private static void AddTap(List<string> requests, AchievementGrade grade, bool isBreak, bool isEx)
    {
        if (isBreak)
        {
            requests.Add("break_tap.wav");
            if (grade == AchievementGrade.Perfect) requests.Add("break.wav");
        }
        else requests.Add(isEx ? "tap_ex.wav" : PlaybackEvent.KindFor(grade) switch
        {
            PlaybackEventKind.Good => "tap_good.wav",
            PlaybackEventKind.Great => "tap_great.wav",
            _ => "tap_perfect.wav"
        });
    }

    private static SoundClip Decode(string path, double? duration = null)
    {
        using var reader = AudioDecoder.Open(path);
        if (reader.TotalTime > TimeSpan.FromMinutes(1)) throw new InvalidDataException("单个音效超过 60 秒。");
        ISampleProvider samples = reader.ToSampleProvider();
        samples = samples.WaveFormat.Channels switch
        {
            1 => new MonoToStereoSampleProvider(samples),
            2 => samples,
            _ => throw new InvalidDataException("音效需为单声道或双声道。")
        };
        if (samples.WaveFormat.SampleRate != Format.SampleRate)
            samples = new WdlResamplingSampleProvider(samples, Format.SampleRate);
        if (duration is double length) samples = samples.Take(TimeSpan.FromSeconds(length));
        var data = new List<float>();
        var buffer = new float[8192];
        int count;
        while ((count = samples.Read(buffer, 0, buffer.Length)) != 0) data.AddRange(buffer.AsSpan(0, count));
        if (data.Count == 0) throw new InvalidDataException("音效文件没有音频数据。");
        return new SoundClip(data.ToArray());
    }

    public void Dispose()
    {
        StopPreview();
        StopCelebration();
    }

    private sealed record SoundClip(float[] Samples);

    private sealed class ClipVoice(SoundClip clip) : ISampleProvider
    {
        private int _position;
        public WaveFormat WaveFormat => Format;

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, clip.Samples.Length - _position);
            Array.Copy(clip.Samples, _position, buffer, offset, n);
            _position += n;
            return n;
        }
    }
}
