using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>两个视口共用同一批人物顶点。手臂索引独立，第一人称只画双臂。</summary>
internal sealed class CharacterMesh
{
    internal readonly List<SceneVertex> Vertices = [];
    internal readonly List<int> Indices = [];
    private Vector3? _palm;
    private int _side;
    internal int Arms { get; private set; }

    // 第一人称的前臂缩窄和外移只用于腕部以上。张开的手指可能比手腕更远离掌心。
    private float _keyLift = 1;
    internal void BeginArm(Vector3 palm, int side)
    {
        _palm = palm;
        _side = side;
        _keyLift = 1;
    }

    internal void BeginFingers(float keyLift)
    {
        _palm = null;
        _keyLift = keyLift;
    }

    internal bool Gloves { get; set; }
    internal readonly TongueMotion Tongue = new();

    internal void Build(PlayerPose pose, float blink = 0, double laughTime = -1, GloveTug tug = default)
    {
        _side = 0;
        _keyLift = 1;
        Vertices.Clear();
        Indices.Clear();
        if (laughTime >= 0)
        {
            PlayerModel.DrawLaugh(this, laughTime);
            Arms = Indices.Count;
        }
        else
        {
            PlayerModel.DrawBody(this, pose, blink);
            Arms = Indices.Count;
            PlayerModel.DrawArm(this, pose.Left, -1, tug: tug);
            PlayerModel.DrawArm(this, pose.Right, 1, tug: tug);
            _palm = null;
        }
    }

    // 截面的两个半轴可独立变化。U × V 指向路径起点。
    internal readonly record struct Ring(Vector3 Center, Vector3 U, Vector3 V, Vector3 Color)
    {
        public Vector3 Point(Vector2 dir) => Center + U * dir.X + V * dir.Y;

        public static Ring Interpolate(Ring a, Ring b, Ring c, Ring d, float t)
        {
            Vector3 Curve(Vector3 p, Vector3 q, Vector3 r, Vector3 s) =>
                q + .5f * t * (r - p + t * (2*p - 5*q + 4*r - s + t * (3*(q-r) + s-p)));
            return new(Curve(a.Center, b.Center, c.Center, d.Center),
                Curve(a.U, b.U, c.U, d.U), Curve(a.V, b.V, c.V, d.V), Vector3.Lerp(b.Color, c.Color, t));
        }
    }

    private static readonly Vector2[] Circle = Enumerable.Range(0, 96)
        .Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 96), MathF.Sin(i * MathF.Tau / 96))).ToArray();

    // 由相邻截面求顶点法线，顶点在相邻三角形之间复用。
    public void Surface(ReadOnlySpan<Ring> controls, int sides, int steps,
        Func<float, Vector2, Vector3, (Vector3 Color, float Mask)>? paint = null,
        Vector3 overlay = default, Func<float, Vector2, Vector3, Vector3>? sculpt = null,
        Func<float, Vector2, Vector2>? knit = null)
    {
        var total = (controls.Length - 1) * steps;
        Vertices.EnsureCapacity(Vertices.Count + (total + 1) * sides);
        Indices.EnsureCapacity(Indices.Count + total * sides * 6);
        var previous = controls[0];
        var row = previous;
        for (int j = 0; j <= total; j++)
        {
            var next = controls[^1];
            if (j + 1 < total)
            {
                int k = (j + 1) / steps;
                next = Ring.Interpolate(controls[Math.Max(0, k - 1)], controls[k], controls[k + 1],
                    controls[Math.Min(k + 2, controls.Length - 1)], (j + 1) % steps / (float)steps);
            }

            // 按截面到本侧掌心的距离连续淡出，抬手时指尖仍然可见。
            float distance = _palm.HasValue ? Vector3.Distance(row.Center, _palm.Value) : 0;
            // 指根跟随手掌，往指腹逐渐过渡到各自接触面的高度。
            float lift = float.Lerp(1, _keyLift, Math.Min(1, 2f * j / total));
            int start = Vertices.Count, last = start - sides;
            for (int i = 0; i < sides; i++)
            {
                var dir = Circle[i * Circle.Length / sides];
                var along = next.Point(dir) - previous.Point(dir);
                var tangent = dir.X * row.V - dir.Y * row.U;
                if (tangent.LengthSquared() < 1e-12f)
                    tangent = dir.X * (next.V + previous.V) - dir.Y * (next.U + previous.U);
                var normal = Vector3.Normalize(Vector3.Cross(along, tangent));
                var (color, mask) = paint == null ? (row.Color, 0f) : paint(j / (float)steps, dir, row.Color);
                var point = row.Point(dir);
                if (sculpt != null) point = sculpt(j / (float)steps, dir, point);
                Vertices.Add(new(point, normal, Vector3.Lerp(color, overlay, Math.Clamp(mask, 0, 1)) / 255, new(distance, _side * lift),
                    knit?.Invoke(j / (float)steps, dir) ?? default));
            }
            if (j > 0)
                for (int i = 0; i < sides; i++)
                {
                    int k = (i + 1) % sides;
                    Indices.Add(last + i);
                    Indices.Add(start + i);
                    Indices.Add(last + k);
                    Indices.Add(last + k);
                    Indices.Add(start + i);
                    Indices.Add(start + k);
                }
            previous = row;
            row = next;
        }
    }
}
