namespace MaiPlay.Audio;

internal static class ButtonStrike
{
    // 固定一组音色，重播和跳转时同一击保持一致。合成只在首次使用时执行。
    internal static readonly float[][] Clips = Enumerable.Range(0, 12).Select(i => Render(i, false)).ToArray();
    internal static readonly float[][] Sweeps = Enumerable.Range(0, Clips.Length).Select(i => Render(i, true)).ToArray();

    private static float[] Render(int index, bool sweep)
    {
        var random = new Random(513 + index);
        double Vary(double amount) => 1 + amount * (2 * random.NextDouble() - 1);
        int rate = SoundEffects.Format.SampleRate;
        var mono = new double[rate * 15 / 100];
        double tuning = Vary(.038);
        double body = Vary(.28);
        double palm = sweep ? .54 : 1;

        // 手掌接触、键帽触底和机框反射。用短噪声脉冲激励各共振频段。
        void Burst(double delay, double force, double decay, double brightness)
        {
            int start = (int)(delay * rate);
            void Band(double frequency, double width, double level)
            {
                double radius = Math.Exp(-Math.PI * width / rate);
                double angle = Math.Tau * frequency * tuning * Vary(.018) / rate;
                double a = 2 * radius * Math.Cos(angle), b = radius * radius;
                double gain = level * force * Math.Sqrt(1 - b) * Math.Sin(angle);
                double fall = Math.Exp(-1 / (rate * decay)), prev = 0, older = 0;
                for (int i = start; i < mono.Length && gain > .00001; i++)
                {
                    double sample = a * prev - b * older + gain * (random.NextDouble() * 2 - 1);
                    mono[i] += sample;
                    older = prev;
                    prev = sample;
                    gain *= fall;
                }
            }

            // 键帽和面板的低频共振在触底后仍然可闻，高频碰撞声迅速衰减。
            Band(585, 58, 1.1 * body * palm);
            Band(755, 67, 1.05 * palm);
            Band(935, 135, .67 * brightness);
            Band(1110, 125, .66 * brightness);
            Band(1230, 95, .76 * brightness);
            Band(1520, 210, .78 * brightness);
            Band(1880, 420, .62 * brightness);
            Band(2670, 910, .47 * brightness);
            Band(4750, 2350, .38 * brightness);
            Band(7800, 3100, .22 * brightness);
        }

        // 续击时手掌没有重新落下，保留键帽触底和沿键面滑过的短摩擦声。
        if (!sweep) Burst(0, .38 * Vary(.28), .0018, .65);
        Burst(.002 * Vary(.4), 1, .0032, Vary(.26));
        Burst(.006 * Vary(.35), .32 * Vary(.35), .0024, 1.2);
        Burst(.010 * Vary(.25), .21, .021, .72);
        if (sweep)
        {
            Burst(.004, .24, .032, .95);
            Burst(.021 * Vary(.25), .26, .004, .75);
        }
        else Burst(.024 * Vary(.35), .14 * Vary(.4), .004, 1.35);

        double scale = (sweep ? .58 : .79) * Vary(.12) / mono.Max(Math.Abs);
        var stereo = new float[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++)
            stereo[2 * i] = stereo[2 * i + 1] = (float)(mono[i] * scale);
        return stereo;
    }
}
