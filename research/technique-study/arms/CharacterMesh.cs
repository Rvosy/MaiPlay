using System.Numerics;
using System.Reflection;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 接收 PlayerModel.DrawArm 的截面。与渲染器的 CharacterMesh.Surface 保持相同的曲线、角采样和三角剖分。
// 直接比较世界坐标的三角形，省去着色、投影与光栅化。
internal sealed class CharacterMesh
{
    private static readonly Action<CharacterMesh, ArmPose, int> DrawArm = BindArm();

    private static Action<CharacterMesh, ArmPose, int> BindArm()
    {
        var method = typeof(PlayerModel).GetMethod("DrawArm", BindingFlags.NonPublic | BindingFlags.Static)!;
        if (method.GetParameters().Length == 3)
            return method.CreateDelegate<Action<CharacterMesh, ArmPose, int>>();
        // 支持带演出手掌朝向的角色模型，普通游玩仍使用默认朝向。
        var draw = method.CreateDelegate<Action<CharacterMesh, ArmPose, int, Vector3?>>();
        return (mesh, pose, side) => draw(mesh, pose, side, null);
    }

    private static readonly Vector2[] Circle = Enumerable.Range(0, 96)
        .Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 96), MathF.Sin(i * MathF.Tau / 96))).ToArray();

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

        // 各坐标上的极值由 U*cosθ + V*sinθ 的振幅给出。
        public Bounds Box()
        {
            var half = Vector3.SquareRoot(U * U + V * V);
            return new(Center - half, Center + half);
        }
    }

    internal readonly record struct Bounds(Vector3 Min, Vector3 Max)
    {
        public Bounds Union(Bounds b) => new(Vector3.Min(Min, b.Min), Vector3.Max(Max, b.Max));
        public bool Overlaps(Bounds b) => Min.X <= b.Max.X && Max.X >= b.Min.X &&
            Min.Y <= b.Max.Y && Max.Y >= b.Min.Y && Min.Z <= b.Max.Z && Max.Z >= b.Min.Z;
    }

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C)
    {
        public Bounds Box => new(Vector3.Min(Vector3.Min(A, B), C), Vector3.Max(Vector3.Max(A, B), C));

        // Möller–Trumbore 线段测试。只计穿过三角面内部的边，排除共面和恰好贴边。
        public bool PiercedBy(Vector3 start, Vector3 end)
        {
            var u = B - A;
            var v = C - A;
            var direction = end - start;
            var p = Vector3.Cross(direction, v);
            var det = Vector3.Dot(u, p);
            if (det == 0) return false;
            var offset = start - A;
            var s = Vector3.Dot(offset, p) / det;
            if (s <= 0 || s >= 1) return false;
            var q = Vector3.Cross(offset, u);
            var t = Vector3.Dot(direction, q) / det;
            if (t <= 0 || s + t >= 1) return false;
            var distance = Vector3.Dot(v, q) / det;
            return distance > 0 && distance < 1;
        }

        public bool Intersects(Triangle b) => Box.Overlaps(b.Box) &&
            (PiercedBy(b.A, b.B) || PiercedBy(b.B, b.C) || PiercedBy(b.C, b.A) ||
             b.PiercedBy(A, B) || b.PiercedBy(B, C) || b.PiercedBy(C, A));
    }

    private readonly record struct Strip(Ring From, Ring To, Bounds Box, string Part)
    {
        public void Triangulate(Span<Triangle> triangles)
        {
            var sides = triangles.Length / 2;
            var a = From.Point(Circle[0]);
            var b = To.Point(Circle[0]);
            for (var i = 0; i < sides; i++)
            {
                var direction = Circle[(i + 1) % sides * Circle.Length / sides];
                var c = From.Point(direction);
                var d = To.Point(direction);
                triangles[2 * i] = new(a, b, c);
                triangles[2 * i + 1] = new(c, b, d);
                a = c;
                b = d;
            }
        }
    }

    private sealed class SurfaceData(int rows, int sides)
    {
        public readonly Strip[] Strips = new Strip[rows];
        public Bounds Box;
        private readonly Triangle[] _triangles = new Triangle[2 * sides * rows];
        private readonly bool[] _ready = new bool[rows];

        public void Reset() => Array.Clear(_ready);

        public ReadOnlySpan<Triangle> Facets(int strip)
        {
            var span = _triangles.AsSpan(strip * sides * 2, sides * 2);
            if (!_ready[strip])
            {
                Strips[strip].Triangulate(span);
                _ready[strip] = true;
            }
            return span;
        }
    }

    private readonly List<SurfaceData> _surfaces = [];
    private int _index;

    private void Capture(ArmPose arm, int side)
    {
        _index = 0;
        DrawArm(this, arm, side);
    }

    // 第一人称的键程和手臂缩放只影响着色器，世界坐标下的三角面保持原样。
    internal void BeginArm(Vector3 palm, int side) { }
    internal void BeginFingers(float keyLift) { }

    public void Surface(ReadOnlySpan<Ring> controls, int sides, int steps,
        Func<float, Vector2, Vector3, (Vector3 Color, float Mask)>? paint = null,
        Vector3 overlay = default, int blendRoot = 0)
    {
        // DrawArm 先绘制肩、肘、腕、掌的连续曲面，再依次绘制各指。
        var main = _index == 0;
        if (main && controls.Length is not (18 or 19 or 20))
            throw new InvalidOperationException("请按当前 DrawArm 的关节截面更新部位划分。");
        var total = (controls.Length - 1) * steps;
        if (_surfaces.Count == _index) _surfaces.Add(new(total, sides));
        var surface = _surfaces[_index++];
        surface.Reset();
        var row = controls[0];
        var box = row.Box();
        surface.Box = box;
        for (var j = 1; j <= total; j++)
        {
            var k = j / steps;
            var next = j == total ? controls[^1] : Ring.Interpolate(controls[Math.Max(0, k - 1)], controls[k],
                controls[k + 1], controls[Math.Min(k + 2, controls.Length - 1)], j % steps / (float)steps);
            var nextBox = next.Box();
            var part = !main ? "finger" : ((j - 1) / steps) switch
            {
                < 5 => "upperArm", < 9 => "elbow", < 12 => "forearm", < 14 => "wrist", _ => "palm"
            };
            surface.Strips[j - 1] = new(row, next, box.Union(nextBox), part);
            surface.Box = surface.Box.Union(nextBox);
            row = next;
            box = nextBox;
        }
    }

    public static void Intersections(PlayerPose pose, CharacterMesh left, CharacterMesh right,
        HashSet<(string Left, string Right)> hits)
    {
        hits.Clear();
        left.Capture(pose.Left, -1);
        right.Capture(pose.Right, 1);
        foreach (var a in left._surfaces)
        foreach (var b in right._surfaces)
        {
            if (!a.Box.Overlaps(b.Box)) continue;
            for (var i = 0; i < a.Strips.Length; i++)
            {
                var row = a.Strips[i];
                if (!row.Box.Overlaps(b.Box)) continue;
                for (var j = 0; j < b.Strips.Length; j++)
                {
                    var other = b.Strips[j];
                    if (!row.Box.Overlaps(other.Box)) continue;
                    var pair = (row.Part, other.Part);
                    if (!hits.Contains(pair) && Intersect(a.Facets(i), b.Facets(j))) hits.Add(pair);
                }
            }
        }

        static bool Intersect(ReadOnlySpan<Triangle> a, ReadOnlySpan<Triangle> b)
        {
            foreach (var first in a)
            foreach (var second in b)
                if (first.Intersects(second)) return true;
            return false;
        }
    }
}
