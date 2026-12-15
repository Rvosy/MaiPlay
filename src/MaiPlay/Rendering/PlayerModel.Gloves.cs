using System.Numerics;
using MaiPlay.Core;
using Ring = MaiPlay.Rendering.CharacterMesh.Ring;

namespace MaiPlay.Rendering;

internal static partial class PlayerModel
{
    private static readonly Vector3 Yarn = new(255, 204, 9);

    private static void KnitGlove(CharacterMesh mesh, Span<Ring> rings, int sides, int steps, int start, Vector3 cuffShift)
    {
        // 沿原骨架加厚，掌根的短翻边只占腕部一段。
        for (int i = start; i < rings.Length; i++)
        {
            var ring = rings[i];
            float scale = start == 0 ? 1.09f : 1.035f;
            rings[i] = new(ring.Center, ring.U * scale, ring.V * scale,
                i == start ? new(233, 160, 6) : Yarn);
        }
        mesh.Surface(rings, sides, steps, knit: (row, dir) =>
            new(dir.X * (start == 0 ? 4 : 17), (row - start) * 6));
        if (start == 0) return;

        // 翻边沿腕部曲线包裹，纵向罗纹在收口处略微凸起。
        var a = rings[start];
        var b = Ring.Interpolate(rings[start - 1], a, rings[start + 1], rings[start + 2], .5f);
        var c = rings[start + 1];
        // 拉动腕口，靠掌根的一端固定在手套上。
        a = a with { Center = a.Center + cuffShift };
        b = b with { Center = b.Center + cuffShift * .5f };
        Ring Edge(Ring r, float scale, float shade) =>
            new(r.Center, r.U * scale, r.V * scale, Yarn * shade);
        mesh.Surface([
            Edge(a, .91f, .74f), Edge(a, 1.12f, .94f),
            Edge(a with { Center = Vector3.Lerp(a.Center, b.Center, .24f) }, 1.16f, 1.06f),
            Edge(b, 1.14f, .99f), Edge(c, 1.09f, .97f), Edge(c, .97f, .83f)
        ], 96, 3, static (_, dir, color) =>
            (color * (.97f + .055f * MathF.Cos(24 * MathF.Atan2(dir.Y, dir.X))), 0),
            knit: static (row, dir) => new(dir.X * 13, 1 + row * 1.5f));
    }

    private static void DrawFrog(CharacterMesh mesh, HandRig rig, Vector3 heel, int hand)
    {
        var f = rig.Forward;
        var x = Vector3.Normalize(Vector3.Cross(f, rig.Normal));
        var n = Vector3.Cross(x, f);
        for (int side = -1; side <= 1; side += 2)
        {
            var center = Vector3.Lerp(heel, rig.Palm, .55f) + side * .069f * x + .078f * n;
            Ring Disc(float height, float radius, Vector3 tint) =>
                new(center + height * n, radius * x, -radius * f, tint);
            Vector3 moss = new(72, 117, 45), green = new(120, 167, 73), pupil = new(34, 32, 33);
            mesh.Surface([
                Disc(-.046f, 0, moss), Disc(-.024f, .039f, moss), Disc(.002f, .045f, moss),
                Disc(.019f, .042f, green), Disc(.025f, .036f, green), Disc(.028f, .026f, green),
                Disc(.0285f, .025f, pupil), Disc(.031f, .018f, pupil), Disc(.032f, 0, pupil)
            ], 32, 2);
        }

        // 舌根缝在掌背。沿弧长推进截面，摆动时保持布条长度，末端卷起并收圆。
        var root = rig.Palm + .038f * f + .073f * n;
        var pink = new Vector3(247, 128, 170);
        Egg(mesh, root, x * 4.2f, -f * .78f, n * .91f, new(255, 158, 192));
        Span<Vector3> bends = stackalloc Vector3[TongueMotion.Segments + 1];
        mesh.Tongue.Bend(hand, x, f, n, bends);
        const int rows = TongueMotion.Segments * 3;
        Span<Ring> tongue = stackalloc Ring[rows + 1];
        var point = root;
        for (int i = 0; i < tongue.Length; i++)
        {
            float t = i / (float)rows;
            int k = Math.Min(i / 3, TongueMotion.Segments - 1);
            var bend = Vector3.Lerp(bends[k], bends[k + 1], i / 3f - k);
            // 静止时缝口托住布条，尖端随重力下垂。纵向受压时先拱起，再向两侧翻卷。
            float lateral = bend.X - .32f * t * t * x.Y;
            float angle = .33f + .42f * MathF.Sin(MathF.PI * t) - 1.68f * t * t * t
                + .22f * t * f.Y + bend.Y;
            var forward = Vector3.Transform(f, Quaternion.CreateFromAxisAngle(n, -lateral));
            var tangent = MathF.Cos(angle) * forward + MathF.Sin(angle) * n;
            if (i > 0) point += tangent * (.222f / rows);
            var width = Vector3.Transform(Vector3.Cross(forward, n), Quaternion.CreateFromAxisAngle(tangent, bend.Z));
            float cap = Math.Max(0, (t - .75f) * 4);
            float radius = MathF.Sqrt(1 - cap * cap);
            float shade = .96f - .19f * MathF.Exp(-110 * (t - .13f) * (t - .13f));
            tongue[i] = new(point, width * (.052f * radius), Vector3.Cross(width, tangent) * (.009f * radius), pink * shade);
        }
        mesh.Surface(tongue, 48, 1, knit: static (row, dir) => new(dir.X * 7, 1 + row * 1.35f));
    }
}
