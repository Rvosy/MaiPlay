using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MaiPlay.Audio;

/// <summary>One shared WASAPI stream. Only committed frames that have left the queue count as played.</summary>
internal sealed class WaveOutput : IDisposable
{
    private readonly object _gate = new();
    private readonly AutoResetEvent _ready = new(false);
    private readonly AudioClient _client;
    private readonly ISampleProvider _source;
    private readonly Thread _worker;
    private long _submitted, _played;
    private bool _playing, _started, _closed;
    private int _emptyQueues;

    public event Action<StoppedEventArgs>? PlaybackStopped;
    public bool IsPlaying { get { lock (_gate) return _playing; } }
    public double DevicePeriod { get; }
    public long PlayedFrames
    {
        get
        {
            lock (_gate)
            {
                // The endpoint keeps consuming queued frames even if the render thread is delayed.
                if (_started && _playing && !_closed)
                {
                    try { _played = _submitted - _client.CurrentPadding; }
                    catch (COMException) { /* The render loop reports endpoint failures. */ }
                }
                return _played;
            }
        }
    }

    public WaveOutput(ISampleProvider source)
    {
        _source = source;
        _worker = new Thread(Render) { IsBackground = true, Name = "MaiPlay WASAPI" };
        using var devices = new MMDeviceEnumerator();
        using var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        _client = endpoint.AudioClient;
        try
        {
            _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback |
                AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                TimeSpan.FromMilliseconds(100).Ticks, 0, source.WaveFormat, Guid.Empty);
            _client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle());
            try { DevicePeriod = TimeSpan.FromTicks(_client.DefaultDevicePeriod).TotalSeconds; }
            catch (COMException ex) { Trace.TraceWarning($"无法查询音频设备周期：{ex}"); }
            Trace.WriteLine($"WASAPI shared: {source.WaveFormat}, {_client.BufferSize} frames");
        }
        catch
        {
            _client.Dispose();
            _ready.Dispose();
            throw;
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (_playing) return;
            // A pause may have arrived during the first decode, before Start.
            if (_submitted > 0)
            {
                _client.Start();
                _started = true;
            }
            _playing = true;
            if ((_worker.ThreadState & System.Threading.ThreadState.Unstarted) != 0) _worker.Start();
            _ready.Set();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_playing) return;
            if (_started) _client.Stop();
            _played = _submitted - _client.CurrentPadding;
            _playing = false;
        }
    }

    private void Render()
    {
        Exception? error = null;
        nint task = 0;
        try
        {
            task = AvSetMmThreadCharacteristics("Audio", out _);
            if (task == 0) Trace.WriteLine($"MMCSS Audio registration failed: {Marshal.GetLastWin32Error()}");
            var capacity = _client.BufferSize;
            var render = _client.AudioRenderClient;
            // A disconnected endpoint can stop signalling. Recheck padding to surface the device error.
            var period = TimeSpan.FromSeconds((double)capacity / _source.WaveFormat.SampleRate);
            var samples = new float[capacity * 2];
            bool eof = false;
            while (true)
            {
                _ready.WaitOne(period);
                int available;
                lock (_gate)
                {
                    if (_closed) return;
                    if (!_playing) continue;
                    var queued = _client.CurrentPadding;
                    _played = _submitted - queued;
                    if (eof)
                    {
                        if (queued == 0) break;
                        continue;
                    }
                    if (queued == 0 && _started) _emptyQueues++;
                    available = capacity - queued;
                }
                if (available == 0) continue;
                int read = _source.Read(samples, 0, available * 2);
                eof = read < available * 2;
                lock (_gate)
                {
                    if (_closed) return;
                    if (read > 0)
                    {
                        var ptr = render.GetBuffer(read / 2);
                        Marshal.Copy(samples, 0, ptr, read);
                        render.ReleaseBuffer(read / 2, AudioClientBufferFlags.None);
                        _submitted += read / 2;
                    }
                    else if (!_started) break;
                    if (!_started && _playing)
                    {
                        _client.Start();
                        _started = true;
                    }
                }
            }
            lock (_gate) _client.Stop();
        }
        catch (Exception ex) { error = ex; }
        finally
        {
            if (task != 0) AvRevertMmThreadCharacteristics(task);
            lock (_gate) _playing = false;
        }
        PlaybackStopped?.Invoke(new StoppedEventArgs(error));
    }

    public void Dispose()
    {
        lock (_gate) _closed = true;
        _ready.Set();
        if (_worker.IsAlive) _worker.Join();
        _client.Dispose();
        _ready.Dispose();
        if (_emptyQueues > 0) Trace.WriteLine($"WASAPI queue drained during playback {_emptyQueues} time(s)");
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint AvSetMmThreadCharacteristics(string taskName, out uint taskIndex);
    [DllImport("avrt.dll")]
    private static extern bool AvRevertMmThreadCharacteristics(nint handle);
}
