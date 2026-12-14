using System.Numerics;
using Ring = MaiPlay.Rendering.CharacterMesh.Ring;

namespace MaiPlay.Rendering;

/// <summary>三视图的头顶为纵向零点，脚底在 468。正面朝向机台（-Z）。</summary>
internal static partial class PlayerModel
{
    internal const float Unit = PlayerMotion.Unit;
    internal const float ShoulderY = PlayerMotion.ShoulderY;
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static readonly Vector3 Lemon = new(249, 229, 102), Gold = new(253, 206, 56),
        Honey = new(245, 173, 51), Cocoa = new(91, 76, 57), Dark = new(60, 49, 37);

    // 正面半宽、侧面的前后缘分别取样，头、颈、腹部共享一张连续曲面。
    private readonly record struct Section(float Down, float Width, float Front, float Back, Vector3 Tint);
    private static readonly Section[] Profile =
    [
        new(0, 0, 16, -16, Lemon), new(1, 13, 29, -3, Lemon),
        new(5, 24, 40, 9, Lemon), new(13, 35, 51, 18, Lemon),
        new(24, 42, 59, 25, Lemon), new(35, 45, 63, 31, Lemon),
        new(48, 47, 68, 37, new(255, 222, 78)),
        new(57, 49, 69, 41, new(251, 214, 71)),
        new(68, 52, 64, 46, new(251, 211, 65)),
        new(84, 58, 56, 52, new(254, 217, 70)),
        new(101, 70, 54, 58, new(255, 224, 73)),
        new(119, 85, 57, 64, new(255, 227, 76)),
        new(137, 92, 65, 69, new(255, 224, 68)),
        new(159, 89, 78, 73, new(255, 216, 58)),
        new(181, 93, 91, 76, Gold), new(205, 100, 100, 78, Gold),
        new(230, 102, 104, 79, new(255, 201, 44)),
        new(250, 101, 102, 78, new(254, 195, 46)),
        new(272, 97, 95, 74, new(252, 187, 46)),
        new(292, 89, 84, 66, Honey),
        new(308, 80, 70, 56, Honey), new(321, 66, 52, 43, new(240, 160, 45)),
        new(330, 50, 34, 31, new(237, 151, 44)),
        new(336, 28, 18, 16, new(231, 144, 45)),
        new(338, 0, 1, -1, new(229, 142, 44))
    ];

    // 收手后站直，继续用游玩模型的躯干、眼睛、微笑和四肢。
    internal static PlayerPose Rest(PlayerPose pose, float t)
    {
        var amount = Smooth(t);
        var pivot = Z * PlayerMotion.StanceDepth;
        Vector3 Blend(Vector3 from, float x, float down, float front) =>
            Vector3.Lerp(from, pivot + new Vector3(x * Unit, ShoulderY + (134 - down) * Unit, -front * Unit), amount);
        ArmPose Relax(ArmPose arm, int side) => new(
            Blend(arm.Shoulder, side * 77, 122, 17), Blend(arm.Elbow, side * 120, 184, 30),
            Blend(arm.Wrist, side * 118, 237, 61), Blend(arm.Palm, side * 108, 256, 67))
        {
            ShoulderAxis = Vector3.Lerp(arm.ShoulderAxis, X, amount),
            PalmAxis = arm.PalmAxis * (1 - amount)
        };
        return new(Blend(pose.Chest, 0, 134, 0), Blend(pose.Hip, 0, 290, 0),
            Relax(pose.Left, -1), Relax(pose.Right, 1))
        {
            Torso = Quaternion.Slerp(pose.Torso, Quaternion.Identity, amount),
            Pelvis = Quaternion.Slerp(pose.Pelvis, Quaternion.Identity, amount),
            HeadRetraction = pose.HeadRetraction * (1 - amount)
        };
    }

    private static Ring BodyRing(Section section, Vector3 center, Quaternion rotation, float width = 1)
    {
        var right = Vector3.Transform(X, rotation);
        var forward = Vector3.Transform(-Z, rotation);
        return new(center + forward * ((section.Front - section.Back) * (.5f * Unit)),
            right * (section.Width * Unit * width), forward * ((section.Front + section.Back) * .5f * Unit * width), section.Tint);
    }

    public static void Draw(CharacterMesh mesh, PlayerPose pose)
    {
        // 视线留在屏幕上，头部只跟随部分转体。上身、腰和髋部连续过渡。
        var head = Quaternion.Slerp(Quaternion.Identity, pose.Torso, .35f);
        // 双手同时伸往对侧时，头略向后收，给抬高的上臂留出下颌空间。
        Vector3 Head(float down) => pose.Chest + Vector3.Transform(Y * ((134 - down) * Unit), head)
            + Z * (pose.HeadRetraction * Smooth((134 - down) / 55));
        Span<Ring> body = stackalloc Ring[Profile.Length];
        for (int i = 0; i < body.Length; i++)
        {
            var section = Profile[i];
            float weight = Smooth((section.Down - 134) / 173);
            var rotation = section.Down < 134
                ? Quaternion.Slerp(head, pose.Torso, Smooth((section.Down - 68) / 66))
                : Quaternion.Slerp(pose.Torso, pose.Pelvis, weight);
            var center = section.Down < 134 ? Head(section.Down) :
                Vector3.Lerp(pose.Chest, pose.Hip, weight) with { Y = pose.Chest.Y + (134 - section.Down) * Unit };
            body[i] = BodyRing(section, center, rotation);
        }
        mesh.Surface(body, 96, 4, PaintBody, new(251, 239, 216));
        DrawEyes(mesh, Head(32), head, 0);
        DrawSmile(mesh, Head(57), head);
        for (int side = -1; side <= 1; side += 2)
        {
            DrawLeg(mesh, pose.Hip, side, pelvis: pose.Pelvis);
            DrawArm(mesh, side == -1 ? pose.Left : pose.Right, side);
        }
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static (Vector3, float) PaintBody(float row, Vector2 dir, Vector3 color)
    {
        int index = Math.Min(Profile.Length - 2, (int)row);
        float down = float.Lerp(Profile[index].Down, Profile[index + 1].Down, row - index);
        float front = Math.Max(0, dir.Y);
        float chin = Smooth((down - 35) / 32) * (1 - Smooth((down - 67) / 44));
        color -= new Vector3(5, 17, 11) * (front * chin);
        if (down < 60 && front > 0)
        {
            float x = (MathF.Abs(dir.X) - .6f) * 52;
            float y = down - 34;
            color -= new Vector3(27, 24, 12) * Smooth(1 - (x * x + y * y) / 340);
        }
        float underarm = Smooth((down - 128) / 36) * (1 - Smooth((down - 164) / 62));
        color -= new Vector3(12, 36, 17) * (underarm * Smooth((MathF.Abs(dir.X) - .81f) / .19f));
        // 腹斑绕到体侧后变窄，边缘沿体表收拢。
        float top = 136 + 97 * (1 - front);
        float bottom = 235 + 39 * front;
        float distance = Math.Min(Math.Min(down - top, bottom - down), dir.Y * 90);
        return (color, .5f + distance / 2.6f);
    }

    private static void DrawEyes(CharacterMesh mesh, Vector3 center, Quaternion rotation, float blink)
    {
        if (blink >= .99f) return;
        for (int side = -1; side <= 1; side += 2)
        {
            var eye = center + Unit * Vector3.Transform(new Vector3(side * 26.2f, 0, -51), rotation);
            var n = Vector3.Normalize(Vector3.Transform(new Vector3(side * .51f, .21f, -.9f), rotation));
            var u = Vector3.Normalize(Vector3.Cross(n, Vector3.Transform(Y, rotation)));
            var v = Vector3.Cross(u, n) * (1 - blink);
            // 眼球嵌入头部，瞳孔稍向前、向下偏。
            Egg(mesh, eye, u * 12.1f, v * 13.1f, n * 7.7f, new(92, 161, 74));
            var pupil = eye + Unit * (n * 5.9f - side * u * 2.2f - v * 2.1f);
            Egg(mesh, pupil, u * 6.5f, v * 7.1f, n * 3.5f, new(6, 20, 10));
            Egg(mesh, pupil + Unit * (n * 3 + v * 2.3f - u * 1.8f),
                u * .75f, v * .75f, n * .7f, new(116, 145, 100));
        }
    }

    private static void DrawSmile(CharacterMesh mesh, Vector3 center, Quaternion rotation)
    {
        var up = Vector3.Transform(Y, rotation);
        var forward = Vector3.Transform(-Z, rotation);
        var right = Vector3.Transform(X, rotation);
        Span<Ring> smile = stackalloc Ring[13];
        for (int i = 0; i < smile.Length; i++)
        {
            float t = (i - 6) / 6f;
            float r = 1 - t * t;
            smile[i] = new(center + Unit * (right * (21 * t) + up * (1 - 2.2f * r) + forward * (63.6f + 5.25f * r)),
                up * (Unit * (1.15f * r + .12f)), forward * (Unit * 1.15f), new(98, 61, 20));
        }
        mesh.Surface(smile, 12, 2);
    }

    // 半轴单位沿用三视图。第三轴朝向观察面，前两轴叉乘指向其反面。
    private static void Egg(CharacterMesh mesh, Vector3 center, Vector3 u, Vector3 v, Vector3 depth, Vector3 color)
    {
        Span<Ring> rings = stackalloc Ring[13];
        for (int i = 0; i < rings.Length; i++)
        {
            var (r, z) = MathF.SinCos(i * MathF.PI / 12);
            rings[i] = new(center - depth * (z * Unit), u * (r * Unit), v * (r * Unit), color);
        }
        mesh.Surface(rings, 24, 1);
    }

    private readonly record struct Joint(Vector3 Center, float Radius, Vector3 Tint, float Depth = 1,
        Vector3 FlattenAlong = default);

    private static void Limb(CharacterMesh mesh, ReadOnlySpan<Joint> path, Vector3 across, int sides, int steps,
        int blendRoot = 0)
    {
        Span<Ring> rings = stackalloc Ring[path.Length];
        for (int i = 0; i < path.Length; i++)
        {
            var point = path[i];
            var axis = Vector3.Normalize(path[Math.Min(i + 1, path.Length - 1)].Center - path[Math.Max(0, i - 1)].Center);
            var normal = Vector3.Cross(across, axis);
            if (normal.LengthSquared() < .0001f)
                normal = Vector3.Cross(Math.Abs(axis.Y) < .9f ? Y : Z, axis);
            normal = Vector3.Normalize(normal);
            across = Vector3.Cross(axis, normal);
            float r = point.Radius * Unit;
            // 手掌的厚度沿掌背法线收窄，避免跟着前臂截面的旋转翻面。
            if (point.FlattenAlong == default)
                rings[i] = new(point.Center, across * r, normal * (r * point.Depth), point.Tint);
            else
            {
                var n = point.FlattenAlong;
                Vector3 Offset(Vector3 dir) => r * (dir + n * (Vector3.Dot(dir, n) * (point.Depth - 1)));
                rings[i] = new(point.Center, Offset(across), Offset(normal), point.Tint);
            }
        }
        mesh.Surface(rings, sides, steps, blendRoot: blendRoot);
    }

    private static void DrawArm(CharacterMesh mesh, ArmPose arm, int side, Vector3? outward = null)
    {
        var (shoulder, elbow, wrist, palm) = arm;
        var upper = elbow - shoulder;
        var lower = wrist - elbow;
        // 用与上下臂相切的圆弧过渡，弯得越紧，切点离肘关节越远。
        var incoming = Vector3.Normalize(upper);
        var outgoing = Vector3.Normalize(lower);
        float cosHalf = (incoming + outgoing).Length() * .5f;
        float tanHalf = (incoming - outgoing).Length() / Math.Max(.001f, 2 * cosHalf);
        float cut = Math.Min(Math.Max(.4f * tanHalf, .24f), .49f * Math.Min(upper.Length(), lower.Length()));
        var entry = elbow - cut * incoming;
        var exit = elbow + cut * outgoing;
        Vector3 Arc(float t)
        {
            float s = 1 - t;
            float weight = 2 * cosHalf * s * t;
            return (s * s * entry + weight * elbow + t * t * exit) / (s * s + weight + t * t);
        }

        var fingers = outward.HasValue ? Vector3.Normalize(palm - wrist) : arm.FingerDirection;
        // 沿实接触长轴展开手指。投影分量与轴的正负无关，换掌缘不会把手翻转。
        var spread = arm.PalmAxis.Length();
        if (spread > 0)
            fingers = Vector3.Normalize(fingers + arm.PalmAxis * Vector3.Dot(arm.PalmAxis, fingers) * 1.5f);
        var across = Vector3.Normalize(Vector3.Cross(fingers, outward ?? PanelSpace.Normal)) * (outward.HasValue ? -side : side);
        var normal = outward ?? Vector3.Cross(across * side, fingers);
        var heel = Vector3.Lerp(wrist, palm, .46f);
        var cuff = wrist - outgoing * .13f;
        var wristCurve = .25f * (cuff + 2 * wrist + heel);
        var root = shoulder - arm.ShoulderAxis * (side * 21 * Unit) + Y * (7 * Unit);
        Limb(mesh, [
            new(root - arm.ShoulderAxis * (side * 16 * Unit), 2, Lemon),
            new(root, 21, new(255, 225, 66)),
            new(shoulder, 21, new(255, 220, 62), 1.24f),
            new(Vector3.Lerp(shoulder, entry, .4f), 24, new(255, 214, 49), 1.15f),
            new(Vector3.Lerp(shoulder, entry, .74f), 22, Gold, 1.06f),
            new(entry, 20.6f, Gold),
            new(Arc(.25f), 20, Gold),
            new(Arc(.5f), 19.6f, Gold),
            new(Arc(.75f), 19.3f, Gold),
            new(exit, 18.9f, Gold),
            new(Vector3.Lerp(exit, wrist, .4f), 17, new(251, 194, 41)),
            new(elbow + lower * .78f, 14.1f, new(225, 160, 46)),
            new(cuff, 11.9f, new(176, 131, 52), .95f, normal),
            new(wristCurve, 10.3f, new(122, 96, 58), .84f, normal),
            new(heel, 10.8f, Cocoa, .69f, normal),
            new(palm, 11.7f, Cocoa, .53f, normal),
            new(palm + fingers * .065f, 10.2f, Cocoa, .51f, normal),
            new(palm + fingers * .12f, 5, Dark, .58f, normal),
            new(palm + fingers * .135f, 0, Dark)
        ], X, 32, 3, 4);

        var drop = arm.FingerDrop;
        for (int i = -1; i <= 1; i++)
        {
            var basePoint = palm + across * (i * .091f);
            var tip = basePoint + fingers * (i == 0 ? ArmPose.FingerLength : .188f) - normal * drop + across * (i * (.014f + .060f * spread));
            // 按键时让指腹截面与键帽相切，掌心略微抬起。
            var knuckle = Vector3.Lerp(Vector3.Lerp(basePoint, tip, .73f) + normal * .017f,
                tip - fingers * .06f + normal * .034f, arm.Button);
            Limb(mesh, [
                new(basePoint, 2.8f, Cocoa),
                new(basePoint + fingers * .065f, 3.85f, Cocoa),
                new(knuckle, 3.25f, new(74, 61, 45)),
                new(tip, ArmPose.FingerRadius, Dark),
                new(tip + fingers * .019f + normal * float.Lerp(-.012f, .034f, arm.Button), 0, Dark)
            ], across, 16, 3, 1);
        }
        var inward = outward.HasValue || fingers.Y < 0 ? across : -across;
        var thumb = palm + (.166f + .018f * spread) * inward;
        Limb(mesh, [
            new(heel + .04f * inward, 4, Cocoa),
            new(thumb - fingers * .031f, 4.65f, Cocoa),
            new(thumb + .06f * fingers + .051f * inward - .017f * normal, 3.7f, Cocoa),
            new(thumb + .104f * fingers + .046f * inward - .03f * normal, 0, Dark)
        ], normal, 16, 3, 1);
    }

    private static void DrawLeg(CharacterMesh mesh, Vector3 hip, int side, float kneeBend = 0, Quaternion? pelvis = null)
    {
        var thigh = hip + Vector3.Transform(side * X * (51 * Unit), pelvis ?? Quaternion.Identity);
        var ankle = new Vector3((side * 65 - kneeBend * 17) * Unit, -5.06f + 30 * Unit, hip.Z + side * .04f);
        var knee = X * (kneeBend * Unit * 35) + Vector3.Lerp(thigh, ankle, .5f) - Z * (.085f + Math.Max(0, -2.66f - hip.Y) * .26f);
        var heel = ankle - Y * (17 * Unit);
        Limb(mesh, [
            new(thigh + Y * .32f, 10, Honey),
            new(thigh, 30.5f, new(235, 158, 46), 1.17f),
            new(Vector3.Lerp(thigh, knee, .45f), 27.5f, new(241, 172, 49), 1.18f),
            new(knee, 22, new(247, 182, 46), 1.04f),
            new(Vector3.Lerp(knee, ankle, .48f), 15.5f, new(233, 158, 47)),
            new(Vector3.Lerp(knee, ankle, .84f), 9.7f, new(184, 125, 50)),
            new(ankle, 7.6f, new(163, 115, 51), 1.35f),
            new(heel + Y * .095f, 8.8f, new(154, 112, 58), 1.42f),
            new(heel, 10.6f, new(145, 110, 66), 1.53f),
            new(heel - Y * .11f, 3, Cocoa)
        ], X, 32, 4, 3);

        // 外撇的脚掌分为两个圆钝的趾尖。
        var forward = Vector3.Normalize(new Vector3(.99f * side, 0, -1));
        var lateral = Vector3.Cross(forward, Y);
        Vector3 Foot(float reach, float height, float spread = 0) =>
            heel + (forward * reach + Y * (height - 13) + lateral * (spread * side)) * Unit;
        Limb(mesh, [
            new(Foot(-15, 10), 0, Cocoa),
            new(Foot(-10, 11), 11, new(142, 109, 66), .67f),
            new(Foot(0, 12), 16, new(176, 131, 71), .7f),
            new(Foot(17, 10), 19, new(160, 124, 73), .51f),
            new(Foot(37, 7), 18, new(124, 100, 67), .37f),
            new(Foot(51, 6), 3, Cocoa)
        ], lateral, 24, 3, 4);
        for (int i = -1; i <= 1; i += 2)
            Limb(mesh, [
                new(Foot(21, 9, 7*i), 9, new(152, 118, 76), .78f),
                new(Foot(41, 7, 12*i), 10, new(125, 99, 65), .67f),
                new(Foot(61, 5, 19*i), 7.2f, Cocoa, .68f),
                new(Foot(69, 5, 19*i), 0, Dark)
            ], lateral, 16, 3, 2);
    }
}
