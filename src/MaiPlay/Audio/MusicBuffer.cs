using System.Collections.Concurrent;
using NAudio.Wave;

namespace MaiPlay.Audio;

/// <summary>Decode and resample ahead on a separate thread. Recycle one second of stereo PCM.</summary>
internal sealed class MusicBuffer(ISampleProvider source) : ISampleProvider, IDisposable
{
    private readonly BlockingCollection<float[]> _free = new();
    private readonly BlockingCollection<(float[] Samples, int Count)> _ready = new();
    private Thread? _decoder;
    private volatile bool _closed;
    private Exception? _failure;
    private float[]? _current;
    private int _position, _length;
    public WaveFormat WaveFormat => source.WaveFormat;

    private void Decode()
    {
        try
        {
            foreach (var block in _free.GetConsumingEnumerable())
            {
                if (_closed) break;
                int count = source.Read(block, 0, block.Length);
                if (count == 0) break;
                _ready.Add((block, count));
            }
        }
        catch (Exception ex) { _failure = ex; }
        finally { _ready.CompleteAdding(); }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (_decoder == null)
        {
            for (int i = 0; i < 10; i++) _free.Add(new float[WaveFormat.SampleRate / 10 * 2]);
            _decoder = new Thread(Decode) { IsBackground = true, Name = "MaiPlay decode" };
            _decoder.Start();
        }
        int written = 0;
        while (written < count)
        {
            if (_position == _length)
            {
                if (_current != null) _free.Add(_current);
                _current = null;
                if (!_ready.TryTake(out var next, Timeout.Infinite))
                {
                    if (_failure != null) throw new IOException($"音乐解码失败：{_failure.Message}", _failure);
                    break;
                }
                (_current, _length) = next;
                _position = 0;
            }
            int n = Math.Min(count - written, _length - _position);
            Array.Copy(_current!, _position, buffer, offset + written, n);
            _position += n;
            written += n;
        }
        return written;
    }

    public void Dispose()
    {
        _closed = true;
        _free.CompleteAdding();
        _decoder?.Join();
        _ready.Dispose();
        _free.Dispose();
    }
}
