using System.Globalization;
using System.Numerics;
using Ring = MaiPlay.Rendering.CharacterMesh.Ring;
using static System.MathF;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal static partial class PlayerModel
{
    // 第二版预览的 30 Hz 动作，从标题消失后的第一帧开始。
    private static readonly Lazy<float[][]> LaughFrames = new(() =>
    {
        using var reader = new StreamReader(typeof(PlayerModel).Assembly.GetManifestResourceStream("MaiPlay.Rendering.Laugh.csv")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToArray();
    });

    // 快速进入捧腹姿势，笑声开始后按原始帧率同步动作。
    private const int FirstVoicedFrame = 17;
    internal const double Attack = .14;
    internal static double LaughDuration => Attack + (LaughFrames.Value.Length - FirstVoicedFrame) / 30d;

    internal static void DrawLaugh(CharacterMesh mesh, double time)
    {
        var frames = LaughFrames.Value;
        var frame = time < Attack ? FirstVoicedFrame * time / Attack
            : Math.Min(FirstVoicedFrame + (time - Attack) * 30, frames.Length - 1);
        int index = (int)frame;
        float Sample(int channel) => float.Lerp(frames[index][channel], frames[Math.Min(index + 1, frames.Length - 1)][channel], (float)(frame - index));
        float bend = .76f * Sample(0), lean = Sample(1), grip = Sample(2), pulse = Sample(3), jaw = Sample(4), blink = Sample(5);
        float squat = Max(0, bend) * 31 + 3 * pulse;
        Vector3 hip = new(-32 * lean * Unit, -5.06f + (178 - squat) * Unit, PlayerMotion.StanceDepth);
        Quaternion Rotation(float down)
        {
            float roll = -lean * (.86f - .80f * Smooth((down - 86) / 190));
            float pitch = -bend * (.89f - .69f * Smooth((down - 105) / 220) - (.60f - .42f * Smooth((bend - .85f) / .38f)) * (1 - Smooth((down - 77) / 87)));
            return Quaternion.CreateFromYawPitchRoll(lean * (.49f - .19f * Smooth((down - 80) / 110)), pitch, roll);
        }
        Vector3 Axis(Vector3 a, float down) => Vector3.Transform(a, Rotation(down));
        Vector3 Spine(float down)
        {
            Vector3 v = hip;
            for (int i = 0; i < 24; i++) v += Axis(Y, 290 + (down - 290) * (i + .5f) / 24) * ((290 - down) * Unit / 24);
            float reach = 1 - Smooth((down - 80) / 140);
            v += Unit * reach * (X * (51 * lean) - Y * (18 * Max(0, bend)));
            return v;
        }
        Vector3 Point(float x, float down, float z) => Spine(down) + Axis(new(x * Unit, 0, -z * Unit), down);
        var body = new Ring[Profile.Length];
        for (int i = 0; i < body.Length; i++)
        {
            var s = Profile[i]; float h = s.Down;
            float w = 1 + .011f * pulse * Smooth((h - 120) / 80);
            body[i] = BodyRing(s, Spine(h), Rotation(h), w);
        }
        var faceZ = Axis(Z, 62);
        mesh.Surface(body.AsSpan(0, 12), 96, 10, Expression, new(251, 239, 216), sculpt: Sculpt);
        Mouth(mesh, body, Axis(X, 62), Axis(Y, 62));
        mesh.Surface(body.AsSpan(11), 96, 4, (r, d, c) => PaintBody(r + 11, d, c), new(251, 239, 216));
        DrawEyes(mesh, Spine(32), Rotation(32), blink);
        if (jaw < .04f) DrawSmile(mesh, Spine(57), Rotation(57));
        for (int side = -1; side <= 1; side += 2)
        {
            var kneeBend = Min(1, Max(0, bend)) * Math.Clamp(lean * 1.4f, -.25f, 1);
            DrawLeg(mesh, hip, side, kneeBend);
            Vector3 At(float x, float y, float z) => Point(side * x, y, z);
            float h = 199 + 7 * bend + 2 * pulse - 3 * side * lean;
            float front = 114 + 1.1f * pulse - Max(0, 222 - h) * .19f;
            Vector3 Move(Vector3 a, Vector3 b) => Vector3.Lerp(a, b, grip);
            var shoulder = At(77 + side * lean * 7, 122 + 4 * pulse, 17);
            var elbow = Move(At(120, 184, 30), At(108 + side * lean * 10, 164 + 4 * bend, 65));
            var wrist = Move(At(118, 237, 61), At(41 + side * lean * 26, h - 8, front - 10 - side * lean * 13));
            var palm = Move(At(108, 256, 67), At(15.3f + side * lean * 30, h, front - 5 - side * lean * 5));
            DrawArm(mesh, new(shoulder, elbow, wrist, palm), side, Axis(-Z, h));
        }
        (Vector3, float) Expression(float row, Vector2 dir, Vector3 color)
        {
            var (baseColor, mask) = PaintBody(row, dir, color);
            int k = (int)row;
            if (k > 9 || dir.Y < 0) return (baseColor, mask);
            float y = float.Lerp(Profile[k].Down, Profile[k + 1].Down, row - k);
            float x = Abs(dir.X) * float.Lerp(Profile[k].Width, Profile[k + 1].Width, row - k);
            float t = (x - 27) / 12;
            float d = Abs(y - (30 + 5 * t * t - 1.3f * t));
            float eye = Smooth((2.1f * (1 - t * t * .84f) + .65f - d) / 1.1f) * Smooth((1 - Abs(t)) * 10);
            baseColor = Vector3.Lerp(baseColor, new(29, 12, 7), eye * blink);
            if (jaw < .04f) return (baseColor, mask);
            float a = Opening(x, y);
            float inner = Smooth((a + .25f) / 1.25f);
            var lip = Vector3.Lerp(baseColor, new(143, 68, 28), Smooth((a + 2.8f) / 2.8f));
            var lining = Vector3.Lerp(new(81, 27, 26), new Vector3(18, 7, 17), Smooth(a / 6));
            lining += new Vector3(23, 5, 7) * Smooth((y - 61) / 25);
            return (Vector3.Lerp(lip, lining, inner), 0);
        }
        float Opening(float x, float y)
        {
            float q = x / 32, r = Max(0, 1 - q * q);
            float top = 47 + 6 * r;
            float bottom = top + 2 + 40 * jaw * Pow(r, .58f);
            return Min(32 - x, Min(y - top, bottom - y));
        }
        Vector3 Sculpt(float row, Vector2 dir, Vector3 pos)
        {
            if (dir.Y < 0 || row > 10 || jaw < .04f) return pos;
            int k = (int)row;
            float y = float.Lerp(Profile[k].Down, Profile[k + 1].Down, row - k);
            float x = Abs(dir.X) * float.Lerp(Profile[k].Width, Profile[k + 1].Width, row - k);
            float a = Opening(x, y);
            float depth = Smooth(a / 6) * 15 + Smooth(a / 15) * 9 - 1.3f * Exp(-a * a / 6);
            return pos + faceZ * Unit * depth;
        }

        void Mouth(CharacterMesh mesh, Ring[] rings, Vector3 right, Vector3 up)
        {
            if (jaw < .17f) return;
            Vector3 Surface(float x, float y, float inset)
            {
                int k = 0;
                while (Profile[k + 1].Down < y) k++;
                float f = (y - Profile[k].Down) / (Profile[k + 1].Down - Profile[k].Down);
                var ring = Ring.Interpolate(rings[k - 1], rings[k], rings[k + 1], rings[k + 2], f);
                float u = x / float.Lerp(Profile[k].Width, Profile[k + 1].Width, f);
                return ring.Point(new(u, Sqrt(1 - u * u))) + faceZ * Unit * inset;
            }
            ReadOnlySpan<float> positions = [4.8f, 13.5f, 20.6f, 26.3f];
            ReadOnlySpan<float> widths = [6.25f, 5.05f, 4.25f, 3.25f];
            // 牙冠沿齿弓排列，随嘴部曲面移动。
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 4; i++)
                {
                    float x = side * positions[i];
                    float y = 53 - 6 * x * x / 1024;
                    float w = widths[i];
                    var enamel = new Vector3(255, 250, 245) * (1 - .043f * i);
                    var axis = Vector3.Normalize(Surface(x + 1, y, 4) - Surface(x - 1, y, 4));
                    var normal = Vector3.Normalize(Vector3.Cross(up, axis));
                    var center = Surface(x, y + 2.2f, 5.4f);
                    var path = new Ring[6];
                    int j = 0;
                    foreach (var (h, r, c) in new (float, float, float)[] { (6, .1f, .5f), (3, 1, .67f), (-2, 1, .92f), (-4.6f, .94f, 1), (-5.45f, .78f, 1), (-6.15f, 0, .95f) })
                        path[j++] = new(center + up * (h * Unit), axis * (r * w * Unit), normal * (r * 3.2f * Unit), enamel * c);
                    mesh.Surface(path, 32, 3);
                }
            }
            var lower = new Ring[23];
            for (int i = 0; i < lower.Length; i++)
            {
                float t = (i - 11) / 11f, x = 15 * t;
                float y = 49 + 6 * (1 - x * x / 1024) + 40 * jaw * Pow(1 - x * x / 1024, .58f);
                float radius = Min(1, (1 - Abs(t)) * 8);
                lower[i] = new(Surface(x, y - .7f - t * t * 1.2f, 5.8f + 2 * t * t), up * (radius * Unit * 5.4f), -faceZ * (radius * Unit * 2.6f), new Vector3(255, 244, 235) * (1 - .25f * t * t));
            }
            mesh.Surface(lower, 32, 3);
            Egg(mesh, Surface(0, 54 + 37 * jaw, 18), right * 13, up * (6 * jaw), -faceZ * 4, new(91, 30, 42));
        }
    }
}
