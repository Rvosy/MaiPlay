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
        double travel = .0032 * Vary(.3);

        // 手掌接触、键帽触底和机框反射。用短噪声脉冲激励各共振频段。
        void Burst(double delay, double force, double decay, double shell, double edge, double impact = 0)
        {
            int start = (int)(delay * rate);
            void Band(double frequency, double width, double level)
            {
                double radius = Math.Exp(-Math.PI * width / rate);
                double angle = Math.Tau * frequency * tuning * Vary(.018) / rate;
                double a = 2 * radius * Math.Cos(angle), b = radius * radius;
                double gain = level * force * Math.Sqrt(1 - b) * .5;
                double fall = Math.Exp(-1 / (rate * decay)), prev = 0, older = 0;
                for (int i = start; i < mono.Length && gain > .00001; i++)
                {
                    double sample = a * prev - b * older + gain * (random.NextDouble() * 2 - 1);
                    // 二阶带通，抑制共振频段外的低频和高频。
                    mono[i] += sample - older;
                    older = prev;
                    prev = sample;
                    gain *= fall;
                }
            }

            // 面板低频和键帽硬边的高频分别激励，避免每次碰撞都带同一个基音。
            Band(555, 105, .78 * body * shell);
            Band(735, 85, .9 * shell);
            Band(1020, 92, 1.19 * shell);
            Band(1240, 105, 1.08 * shell);
            Band(1420, 215, .71 * shell);
            Band(1820, 420, .59 * edge);
            Band(2250, 330, .61 * edge);
            Band(2530, 270, .62 * edge);
            Band(2820, 350, .67 * edge);
            Band(4180, 1260, .80 * edge);
            Band(6370, 2000, .43 * edge);
            Band(9600, 3400, .24 * edge);
            // 触底时键座随之振动，扫过键面时下压力较小。
            if (impact > 0)
            {
                Band(285, 110, 1.05 * impact);
                Band(440, 165, .8 * impact);
            }
        }

        // 落掌、触底、键帽轻颤。扫键续击省去落掌，保留沿键面滑过的摩擦。
        if (!sweep) Burst(0, .52, .0017, 1, .48);
        Burst(travel, 1, .0035, Vary(.22), Vary(.2), impact: sweep ? .55 : 1);
        Burst(travel + .003 * Vary(.4), .60, .0025, .78, 1.05);
        Burst(travel + .007 * Vary(.25), .36, .0021, .7, .95);
        Burst(.012, .16, .023, 1.05, .88);
        if (sweep)
            Burst(.003, .21, .024, .82, .95);
        else
            Burst(.046 * Vary(.22), .16 * Vary(.58), .0023, .55, 1.35);

        double scale = (sweep ? .58 : .79) * Vary(.12) / mono.Max(Math.Abs);
        var stereo = new float[mono.Length * 2];
        // 两侧机框的反射略微错开，直达声仍居中。
        int left = (int)(rate * .0087), right = (int)(rate * .0113);
        for (int i = 0; i < mono.Length; i++)
        {
            stereo[2 * i] = (float)(scale * (mono[i] + (i >= left ? .13 * mono[i - left] : 0)));
            stereo[2 * i + 1] = (float)(scale * (mono[i] + (i >= right ? .13 * mono[i - right] : 0)));
        }
        return stereo;
    }
}
