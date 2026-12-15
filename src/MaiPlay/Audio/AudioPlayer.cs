using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaiPlay.Audio;

/// <summary>Music time is the number of PCM frames consumed by the output device, never decoder read-ahead.</summary>
public sealed class AudioPlayer(SoundEffects? effects = null) : IDisposable
{
    private const double MaxPlaybackRate = 2;
    private WaveStream? _reader;
    private WaveOutput? _output;
    private VolumeSampleProvider? _volumeProvider;
    private MusicBuffer? _buffer;
    private float _volume = 0.75f;
    private double _pausedPosition;
    private double _outputOrigin;
    private volatile bool _ended;
    private volatile bool _playing;
    private (float Music, float? Note, float? Break, float? Slide, float? BreakSlide, float? Button, bool? Enabled) _pausedMix;
    private (float, float?, float?, float?, float?, float?, bool?) CurrentMix =>
        (_volume, effects?.NoteVolume, effects?.BreakVolume, effects?.SlideVolume, effects?.BreakSlideVolume,
            effects?.ButtonVolume, effects?.Enabled);
    private double _playbackRate = 1;
    private double _outputRate = 1;

    public event Action<Exception>? PlaybackFailed;
    public double StartPosition { get; private set; }
    public double Duration { get; private set; }
    public bool IsPlaying => _playing && !_ended && _output?.IsPlaying == true;
    // The native device can stop before its completion callback reaches the UI thread.
    // Keep its final frame position available during that interval instead of jumping to the last pause.
    public double Position => _ended ? Duration : _playing ? DevicePosition() : _pausedPosition;
    private FrameClock _clock;
    internal double FramePosition => !_playing || _ended || _output == null ? Position :
        _clock.Sample(Position, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency,
            _outputRate, _output.DevicePeriod);

    public double PlaybackRate
    {
        get => _playbackRate;
        set
        {
            if (!double.IsFinite(value) || value is < .25 or > MaxPlaybackRate)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_playbackRate == value) return;
            var resume = IsPlaying;
            Pause();
            var position = Position;
            _playbackRate = value;
            if (_reader != null) Seek(position, resume);
        }
    }
    public float MusicVolume
    {
        get => _volume;
        set { _volume = Math.Clamp(value, 0, 1); if (_volumeProvider != null) _volumeProvider.Volume = _volume; }
    }

    public void Load(string path, double minimumDuration = 0, double leadIn = 0)
    {
        DisposePlayback();
        Duration = 0;
        try
        {
            _reader = AudioDecoder.Open(path);
            StartPosition = -Math.Max(0, leadIn);
            Duration = Math.Max(_reader.TotalTime.TotalSeconds, minimumDuration);
            // 切速不改变时间轴范围，给尾拍失误留出最高倍率下完整播放笑声的时间。
            if (effects != null) Duration = Math.Max(Duration, effects.LastLaughEnd(MaxPlaybackRate));
            CreateOutput(StartPosition);
        }
        catch (Exception e)
        {
            DisposePlayback();
            throw new InvalidOperationException($"无法加载音乐“{Path.GetFileName(path)}”：{e.Message}", e);
        }
    }

    public void Play()
    {
        if (_output == null) throw new InvalidOperationException("请先加载歌曲音乐。");
        if (_ended) Restart();
        // Settings can change while the endpoint still holds samples mixed at the old levels.
        if (!_playing && _pausedMix != CurrentMix) Seek(_pausedPosition);
        _clock = default;
        _playing = true;
        _output!.Play();
    }

    public void Pause()
    {
        if (!IsPlaying) return;
        _output!.Pause();
        _pausedPosition = DevicePosition();
        _pausedMix = CurrentMix;
        _playing = false;
    }

    public void Restart(bool play = false)
        => Seek(StartPosition, play);

    public void Seek(double time, bool play = false)
    {
        if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
        if (_reader == null) return;
        time = Math.Clamp(time, StartPosition, Duration);
        DisposeOutput();
        _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(time, 0, _reader.TotalTime.TotalSeconds));
        CreateOutput(time);
        _ended = time >= Duration;
        if (play && !_ended) Play();
    }

    private void CreateOutput(double origin)
    {
        _pausedMix = CurrentMix;
        _pausedPosition = _outputOrigin = origin;
        _ended = false;
        var prefixed = new SilencePrefixProvider(_reader!.ToSampleProvider(), Math.Max(0, -origin));
        var source = new SilenceTailProvider(prefixed, Duration - origin);
        ISampleProvider playback = source.WaveFormat.Channels switch
        {
            1 => new MonoToStereoSampleProvider(source),
            2 => source,
            _ => throw new InvalidDataException("音乐需为单声道或双声道。")
        };
        var rate = (int)Math.Round(source.WaveFormat.SampleRate * _playbackRate);
        _outputRate = rate / (double)source.WaveFormat.SampleRate;
        playback = new PlaybackRateProvider(playback, rate);
        if (rate != SoundEffects.Format.SampleRate)
            playback = new WdlResamplingSampleProvider(playback, SoundEffects.Format.SampleRate);
        _buffer = new MusicBuffer(playback);
        _volumeProvider = new VolumeSampleProvider(_buffer) { Volume = _volume };
        var mixed = effects?.Mix(_volumeProvider, origin, _outputRate, origin != StartPosition) ?? _volumeProvider;
        var output = new WaveOutput(mixed);
        _output = output;
        output.PlaybackStopped += args =>
        {
            // Stop/Restart may dispatch an old device's completion after it was replaced.
            if (!ReferenceEquals(_output, output)) return;
            if (args.Exception != null)
            {
                _pausedPosition = DevicePosition();
                _playing = false;
                PlaybackFailed?.Invoke(args.Exception);
            }
            else _ended = true;
        };
    }

    private double DevicePosition() => Math.Clamp(_outputOrigin + (_output?.PlayedFrames ?? 0) / (double)SoundEffects.Format.SampleRate * _outputRate,
        StartPosition, Duration);

    private void DisposeOutput()
    {
        var old = _output;
        _output = null;
        _playing = false;
        old?.Dispose();
        _buffer?.Dispose();
        _buffer = null;
    }

    private void DisposePlayback()
    {
        DisposeOutput();
        _reader?.Dispose();
        _reader = null;
        _volumeProvider = null;
        StartPosition = 0;
        _pausedPosition = 0;
        _ended = false;
    }

    public void Dispose() => DisposePlayback();
}

/// <summary>Reinterpret the source sample rate; resampling changes tempo and pitch together.</summary>
internal sealed class PlaybackRateProvider(ISampleProvider source, int sampleRate) : ISampleProvider
{
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, source.WaveFormat.Channels);
    public int Read(float[] buffer, int offset, int count) => source.Read(buffer, offset, count);
}

internal static class AudioDecoder
{
    internal static WaveStream Open(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ogg" or ".oga" => new VorbisWaveReader(path),
        _ => new AudioFileReader(path)
    };
}

/// <summary>Use the same output clock for the notes' entrance before music time zero.</summary>
internal sealed class SilencePrefixProvider(ISampleProvider source, double duration) : ISampleProvider
{
    private long _remaining = (long)Math.Ceiling(duration * source.WaveFormat.SampleRate) * source.WaveFormat.Channels;
    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int silence = (int)Math.Min(count, _remaining);
        Array.Clear(buffer, offset, silence);
        _remaining -= silence;
        if (silence == count) return silence;
        return silence + source.Read(buffer, offset + silence, count - silence);
    }
}

/// <summary>Keep the device clock running through late judgements after a short music file ends.</summary>
internal sealed class SilenceTailProvider(ISampleProvider source, double duration) : ISampleProvider
{
    private readonly long _length = (long)Math.Ceiling(duration * source.WaveFormat.SampleRate) * source.WaveFormat.Channels;
    private long _read;
    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        count = (int)Math.Min(count, _length - _read);
        if (count == 0) return 0;
        int read = source.Read(buffer, offset, count);
        if (read < count) Array.Clear(buffer, offset + read, count - read);
        _read += count;
        return count;
    }
}

// WASAPI 共享缓冲按设备周期更新。帧间匀速推进，既不预支音频，也不落后超过一个周期。
internal struct FrameClock
{
    private double _position;
    private double? _last;

    internal double Sample(double played, double now, double rate, double period)
    {
        var next = _last is { } last ? _position + (now - last) * rate : played;
        _last = now;
        return _position = Math.Clamp(next, played - period * rate, played);
    }
}
