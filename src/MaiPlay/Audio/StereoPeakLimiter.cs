using NAudio.Wave;

namespace MaiPlay.Audio;

/// <summary>Keep summed effects within PCM range, with one gain for both stereo channels.</summary>
internal sealed class StereoPeakLimiter(ISampleProvider source) : ISampleProvider
{
    private const float Ceiling = .98f;
    private readonly double _release = Math.Exp(-1d / (source.WaveFormat.SampleRate * .05));
    private double _gain = 1;

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        for (var i = offset; i < offset + read; i += WaveFormat.Channels)
        {
            float peak = 0;
            for (var channel = 0; channel < WaveFormat.Channels; channel++)
                peak = Math.Max(peak, Math.Abs(buffer[i + channel]));
            var requiredGain = peak > Ceiling ? Ceiling / peak : 1;
            _gain = Math.Min(requiredGain, 1 - (1 - _gain) * _release);
            for (var channel = 0; channel < WaveFormat.Channels; channel++)
                buffer[i + channel] *= (float)_gain;
        }
        return read;
    }

    public void Reset() => _gain = 1;
}
