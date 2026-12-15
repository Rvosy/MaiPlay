using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 在掌背坐标系中模拟窄布条。各段只改变侧弯、俯仰和扭转，弧长由绘制时的固定段长保证。
internal sealed class TongueMotion
{
    internal const int Segments = 8;
    private const int Hz = 120;
    private const int History = Hz * 3 / 4;
    private readonly (long Tick, Vector3 Left, Vector3 Right)[] _samples = new (long, Vector3, Vector3)[History + 2];
    private Func<double, PlayerPose>? _source;
    private GloveAdjustments? _adjustments;
    private double _time;

    internal void SetFrame(Func<double, PlayerPose>? motion, double time, GloveAdjustments? adjustments = null)
    {
        if (_source != motion || _adjustments != adjustments)
        {
            _source = motion;
            _adjustments = adjustments;
            foreach (ref var sample in _samples.AsSpan()) sample.Tick = long.MinValue;
        }
        _time = time;
    }

    // 两手共用固定时刻的轨迹采样。按谱面时间重建阻尼衰减范围内的形变，跳转和变速不依赖渲染帧率。
    private Vector3 Sample(long tick, int side)
    {
        ref var sample = ref _samples[(int)((tick % _samples.Length + _samples.Length) % _samples.Length)];
        if (sample.Tick != tick)
        {
            var time = (double)tick / Hz;
            var pose = _source!(time);
            var tug = _adjustments?.At(time) ?? default;
            Vector3 End(ArmPose arm, int side)
            {
                var rig = tug.Apply(HandRig.Solve(arm, side), side);
                return rig.Palm + .21f * rig.Forward + .073f * rig.Normal;
            }
            sample = (tick, End(pose.Left, -1), End(pose.Right, 1));
        }
        return side < 0 ? sample.Left : sample.Right;
    }

    internal void Bend(int side, Vector3 across, Vector3 forward, Vector3 normal, Span<Vector3> bends)
    {
        bends.Clear();
        if (_source == null) return;
        Span<Vector3> speed = stackalloc Vector3[Segments + 1];
        speed.Clear();
        double frame = _time * Hz;
        long last = (long)Math.Floor(frame);
        var previous = Sample(last - History, side) - Sample(last - History - 1, side);
        for (long tick = last - History + 1; tick <= last; tick++)
        {
            var travel = Sample(tick, side) - Sample(tick - 1, side);
            // 空气阻力与手部加速度共同驱动布条，转向时惯性会先把自由端甩向原来的方向。
            var drag = -14 * travel - 34 * (travel - previous);
            previous = travel;
            drag /= MathF.Sqrt(1 + drag.LengthSquared());
            float lateral = Vector3.Dot(drag, across);
            float lift = .72f * drag.Length() + .58f * Vector3.Dot(drag, normal)
                - .32f * Vector3.Dot(drag, forward);
            var force = new Vector3(lateral * 1.92f, lift * 1.42f, -.68f * lateral);
            for (int i = 1; i <= Segments; i++)
            {
                float t = i / (float)Segments;
                var next = bends[Math.Min(i + 1, Segments)];
                var curvature = bends[i - 1] + next - 2 * bends[i];
                // 缝线端较硬，自由端响应更慢，邻段的弯曲会沿布条传播。
                var spring = float.Lerp(.16f, .024f, t);
                speed[i] = .88f * speed[i] + spring * (t * force - bends[i]) + .32f * curvature;
            }
            float step = tick == last ? (float)(frame - last) : 1;
            for (int i = 1; i <= Segments; i++) bends[i] += step * speed[i];
        }
    }
}
