using System.Numerics;
using Ring = MaiPlay.Rendering.CharacterMesh.Ring;
using MaiPlay.Core;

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

    internal static PlayerPose Reach(PlayerPose live, PlayerPose source, float progress)
    {
        var t = Smooth(progress);
        // 只有入场和收手需要渐变。掌心接近落点时再逐渐让指腹对齐机台。
        Vector4 Target(Vector4 pad) => pad with { W = pad.W * t };
        FingerTargets Fingers(FingerTargets f) => new(Target(f.Thumb), Target(f.Index), Target(f.Middle),
            Target(f.Ring), Target(f.Little))
        {
            Grip = f.Grip with { Weight = f.Grip.Weight * t },
            Inward = f.Inward * t, PalmPair = f.PalmPair * t, Slide = f.Slide * t
        };
        ArmPose Blend(ArmPose a, ArmPose b) => new(
            Vector3.Lerp(a.Shoulder, b.Shoulder, t), Vector3.Lerp(a.Elbow, b.Elbow, t),
            Vector3.Lerp(a.Wrist, b.Wrist, t), Vector3.Lerp(a.Palm, b.Palm, t))
        {
            Targets = Fingers(b.Targets),
            ScreenFingers = float.Lerp(a.ScreenFingers, b.ScreenFingers, t),
            ShoulderAxis = Vector3.Lerp(a.ShoulderAxis, b.ShoulderAxis, t),
            PalmAxis = Vector3.Lerp(a.PalmAxis, b.PalmAxis, t),
            Button = float.Lerp(a.Button, b.Button, t),
            ParallelPalms = float.Lerp(a.ParallelPalms, b.ParallelPalms, t),
            HandProximity = float.Lerp(a.HandProximity, b.HandProximity, t),
            Relaxation = float.Lerp(a.Relaxation, b.Relaxation, t)
        };
        return new(Vector3.Lerp(live.Chest, source.Chest, t), Vector3.Lerp(live.Hip, source.Hip, t),
            Blend(live.Left, source.Left), Blend(live.Right, source.Right))
        {
            Torso = Quaternion.Slerp(live.Torso, source.Torso, t),
            Pelvis = Quaternion.Slerp(live.Pelvis, source.Pelvis, t),
            HeadRetraction = float.Lerp(live.HeadRetraction, source.HeadRetraction, t)
        };
    }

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
            PalmAxis = arm.PalmAxis * (1 - amount),
            Relaxation = float.Lerp(arm.Relaxation, 1, amount)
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

    internal static void DrawBody(CharacterMesh mesh, PlayerPose pose, float blink)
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
        DrawEyes(mesh, Head(32), head, blink);
        DrawSmile(mesh, Head(57), head);
        for (int side = -1; side <= 1; side += 2)
            DrawLeg(mesh, pose.Hip, side, pelvis: pose.Pelvis);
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
        int gloveStart = -1, Vector3 cuffShift = default)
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
        if (mesh.Gloves && gloveStart >= 0) KnitGlove(mesh, rings, sides, steps, gloveStart, cuffShift);
        else mesh.Surface(rings, sides, steps);
    }

    internal static void DrawArm(CharacterMesh mesh, ArmPose arm, int side, Vector3? outward = null, GloveTug tug = default)
    {
        var rig = tug.Apply(HandRig.Solve(arm, side, outward), side);
        var (shoulder, elbow, wrist, palm, fingers, across, normal, index, middle, ring, little, thumb) = rig;
        var grip = arm.Targets.Grip;
        var pinch = grip.Weight;
        var reverse = grip.Reverse ? pinch : 0;
        // 翻腕后掌心可能远离原来的外键锚点。第一人称前臂形变以实际掌心为基准。
        if (!outward.HasValue) mesh.BeginArm(palm, side);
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

        // 前臂到掌骨连续转向，两端分别与前臂和指向相切。
        var cuff = wrist - outgoing * Math.Min(.32f, lower.Length() * .35f);
        // 掌骨末段保持与指根同向，屈腕集中在掌根之前，避免腕部截面翻到手背上。
        var heel = palm - .096f * fingers;
        Vector3 Carpus(float t)
        {
            var s = 1 - t;
            return s*s*s*cuff + 3*s*s*t*wrist + 3*s*t*t*(heel - fingers * .08f) + t*t*t*heel;
        }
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
            new(Vector3.Lerp(exit, cuff, .55f), 16.6f, new(251, 194, 41)),
            new(cuff, 13.5f, new(221, 156, 47), .96f, normal),
            new(Carpus(.25f), 11.5f, new(171, 123, 51), .89f, normal),
            new(Carpus(.5f), 9.7f, new(116, 91, 56), .81f, normal),
            new(Carpus(.75f), 9.5f, Cocoa, .72f, normal),
            new(heel, 11.1f, Cocoa, .56f, normal),
            new(palm, .083f / (2 * CabinetModel.MetersPerUnit * Unit), Cocoa, .44f, normal),
            new(palm + fingers * .057f, 11.2f, Cocoa, .44f, normal),
            new(palm + fingers * .084f, 8, Cocoa, .39f, normal),
            new(palm + fingers * .098f, 0, Dark)
        ], X, 32, 3, gloveStart: 13, cuffShift: tug.CuffShift(side));

        if (mesh.Gloves)
            DrawFrog(mesh, rig, heel, side);

        mesh.BeginFingers(1 - reverse);
        Finger(index, 2.38f);
        Finger(middle, ArmPose.FingerRadius);
        Finger(ring, 2.30f);
        Finger(little, 2.02f);

        void Finger(FingerChain chain, float radius)
        {
            var start = chain.Base;
            var tip = chain.Tip;
            var end = Vector3.Normalize(tip - chain.Second) * (radius * Unit);
            Limb(mesh, [
                new(start, radius * 1.15f, Cocoa),
                new(Vector3.Lerp(start, chain.First, .66f), radius, Cocoa),
                new(chain.First, radius * 1.065f, new(86, 71, 53)),
                new(Vector3.Lerp(chain.First, chain.Second, .58f), radius * .92f, new(83, 68, 50)),
                new(chain.Second, radius * .97f, new(78, 64, 48)),
                new(tip, radius * .92f, new(73, 60, 45)),
                new(tip + end * .64f, radius * .71f, new(69, 56, 42)),
                new(tip + end, 0, Dark)
            ], across, 16, 3, gloveStart: 0);
        }

        // 拇指从大鱼际向外展开，对掌时单独求解掌骨和两个指节。
        mesh.BeginFingers(1 - pinch + reverse);
        var inward = outward.HasValue ? across : -across;
        var thenar = thumb.Base;
        var cap = Vector3.Normalize(thumb.Tip - thumb.Second) * .038f;
        Limb(mesh, [
            new(Carpus(.675f) + .038f * inward, 3, Cocoa),
            new(thenar, 4.8f, Cocoa, .76f, normal),
            new(Vector3.Lerp(thenar, thumb.First, .62f), 5.1f, Cocoa, .72f, normal),
            new(thumb.First, 4.15f, Cocoa, .82f, normal),
            new(Vector3.Lerp(thumb.First, thumb.Second, .5f), 3.2f, Cocoa),
            new(thumb.Second, 2.95f, new(83, 68, 50)),
            new(thumb.Tip, 2.7f, new(75, 62, 46)),
            new(thumb.Tip + .65f * cap, 2.05f, new(70, 57, 42)),
            new(thumb.Tip + cap, 0, Dark)
        ], normal, 16, 3, gloveStart: 0);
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
        ], X, 32, 4);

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
        ], lateral, 24, 3);
        for (int i = -1; i <= 1; i += 2)
            Limb(mesh, [
                new(Foot(21, 9, 7*i), 9, new(152, 118, 76), .78f),
                new(Foot(41, 7, 12*i), 10, new(125, 99, 65), .67f),
                new(Foot(61, 5, 19*i), 7.2f, Cocoa, .68f),
                new(Foot(69, 5, 19*i), 0, Dark)
            ], lateral, 16, 3);
    }
}
