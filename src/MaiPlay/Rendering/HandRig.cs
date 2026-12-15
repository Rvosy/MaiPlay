using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 先解掌面与腕位，再接回前臂。绘制只读取这套骨架，不再移动关节。
internal readonly record struct HandRig(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Palm,
    Vector3 Forward, Vector3 Across, Vector3 Normal, FingerChain Index, FingerChain Middle,
    FingerChain Ring, FingerChain Little, FingerChain Thumb)
{
    private static readonly Vector3 X = Vector3.UnitX;
    private const float Unit = PlayerMotion.Unit;
    private const float MiddleLength = .316f, Knuckle = .036f, Extension = .985f;

    internal static HandRig Solve(ArmPose arm, int side, Vector3? outward = null)
    {
        var (shoulder, elbow, wrist, palm) = arm;
        var fingers = outward.HasValue ? Vector3.Normalize(palm - wrist) : arm.FingerDirection;
        var n = PanelSpace.Normal;
        var targets = arm.Targets;
        var grip = targets.Grip;
        var pinch = grip.Weight;
        var spread = Math.Min(1, arm.PalmAxis.Length());
        // 对拍保留普通拍键时的指缝和虎口，双手合划的横掌仍然收拢。
        var closed = spread * (1 - targets.PalmPair);
        var slide = targets.Slide;
        var free = outward.HasValue ? 0 : (1 - spread) * (1 - slide) * (1 - pinch) * (1 - targets.Inward);
        var parallel = arm.ParallelPalms * free;
        var closeHands = arm.HandProximity * free;
        var lift = ArmPose.Lift(Vector3.Dot(arm.Palm, n) - arm.Button * ArmPose.ButtonLift);
        var relax = arm.Relaxation * (1 - spread) * (1 - pinch);
        // 以圆屏贴图中的实际判定半径投影触点。键帽仍使用机台坐标。
        Vector3 Screen(Vector3 p) => p + (CabinetModel.ScreenScale - 1) * (p - n * Vector3.Dot(p, n));
        var indexGoal = Screen(targets.Index.AsVector3());
        var middleGoal = Screen(targets.Middle.AsVector3());
        var thumbTarget = Screen(targets.Thumb.AsVector3());
        if (!outward.HasValue)
        {
            var pad = palm + fingers * ArmPose.FingerLength;
            var anchor = Vector3.Lerp(Screen(palm), palm, arm.Button);
            // 连拍的回弹由腕部带动，四指维持同一弧度。离面时指尖略高于掌面。
            var tangent = Vector3.Normalize(fingers - n * Vector3.Dot(fingers, n));
            var cock = Vector3.Normalize(tangent + .16f * lift * n);
            fingers = Vector3.Normalize(Vector3.Lerp(cock, fingers, Math.Max(relax, pinch)));
            if (pinch > 0)
            {
                // 只用内外落点之差确定手型。外键锚点随整手升降，所有指腹共用这一平移。
                var key = PanelSpace.World(new((float)grip.Key.X, -(float)grip.Key.Y, 0));
                var glass = Screen(PanelSpace.World(new((float)grip.Glass.X, -(float)grip.Glass.Y, 0)));
                var span = grip.Reverse ? glass - key : key - glass;
                var anchorPad = palm + tangent * ArmPose.FingerLength;
                var fingerPad = grip.Reverse ? anchorPad + span : anchorPad;
                thumbTarget = fingerPad - span - n * (ArmPose.ContactDepth + ArmPose.ButtonLift - .04f);
                pad = Vector3.Lerp(pad, fingerPad, pinch);
                var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(tangent, span), n), Vector3.Dot(tangent, span));
                // 同键时张开虎口，让拇指露在掌缘外；跨键时把更多指长留给前伸。
                var opening = .48f + Math.Clamp((.68f - span.Length()) * 1.2f, 0, .17f);
                var turn = MathF.IEEERemainder(angle + side * opening, 2 * MathF.PI);
                fingers = Vector3.Transform(Vector3.Normalize(Vector3.Lerp(fingers, tangent, pinch)),
                    Quaternion.CreateFromAxisAngle(n, turn * pinch));
            }
            var next = Vector3.Lerp(anchor, pad - fingers * .30f, arm.Button);
            // 内屏扫键按中指实际伸长量反推掌心，扣除键帽高度，再投影到圆屏贴图。
            if (arm.ScreenFingers > 0)
            {
                var reach = Knuckle + Extension * MathF.Sqrt(MiddleLength * MiddleLength - arm.FingerDrop * arm.FingerDrop);
                next += (Screen(pad) - pad - ArmPose.ButtonLift * n - (reach - .30f) * fingers) * arm.ScreenFingers;
            }
            next += n * (.025f * pinch);
            // 跨过另一只手时，离面的手多抬一个掌厚，给手背留出空间。触屏时偏移为零。
            next += n * (ArmPose.ContactDepth * lift * closeHands);
            wrist = next + Vector3.Lerp(wrist - palm, .245f * n - .09f * fingers, pinch);
            // 两掌并排划过中线时，绕掌心把相向的指尖转向上方，保留所有指定的指腹落点。
            if (parallel > 0 && fingers.X * side < 0)
            {
                var forward = PanelSpace.Local(fingers);
                var turn = Quaternion.CreateFromAxisAngle(n, MathF.Atan2(forward.X, forward.Y) * parallel);
                fingers = Vector3.Transform(fingers, turn);
                wrist = next + Vector3.Transform(wrist - next, turn);
            }
            if (slide > 0)
            {
                // 先用两指连线定朝向，以指腹中点反推掌心。转弯时不让两根手指各自追轨。
                var span = middleGoal - indexGoal;
                span -= n * Vector3.Dot(n, span);
                var line = span.LengthSquared() > 1e-8f ? Vector3.Normalize(span) : side * X;
                var forward = Vector3.Normalize(side * Vector3.Cross(n, line) + MathF.Tan((float)SlideFingers.PadAngle) * line);
                var transverse = side * Vector3.Cross(forward, n);
                var center = (indexGoal + middleGoal) * .5f;
                // 出入场沿整手的空中路径升降，触屏时回到精确的双指锚点。
                var middle = Vector3.Lerp(Screen(pad) - .075f * n, center, slide);
                indexGoal += middle - center;
                middleGoal += middle - center;
                var held = middle - .320f * forward + .0675f * transverse + .075f * n;
                fingers = Vector3.Normalize(Vector3.Lerp(fingers, forward, slide));
                next = Vector3.Lerp(next, held, slide);
                wrist = Vector3.Lerp(wrist, held - .222f * forward + .143f * n, slide);
            }
            if (targets.Inward > 0)
            {
                var axis = -side * X;
                next += (.102f * n - .038f * axis) * targets.Inward;
                // 先用中指守中或小指按上区。绕已落指腹转腕，食指或拇指加入后再横向铺平。
                var open = Math.Max(targets.Thumb.W, targets.Index.W);
                var support = Math.Max(targets.Middle.W, targets.Little.W);
                var pivot = targets.Middle.W >= targets.Little.W ? middleGoal : Screen(targets.Little.AsVector3());
                var roll = Quaternion.CreateFromAxisAngle(n, -side * .42f * Math.Max(0, support - open));
                axis = Vector3.Transform(axis, roll);
                next += targets.Inward * (Vector3.Transform(next - pivot, roll) - (next - pivot));
                fingers = Vector3.Normalize(Vector3.Lerp(fingers, axis, targets.Inward));
                wrist = Vector3.Lerp(wrist, next - .32f * axis + .09f * n, targets.Inward);
            }
            if (spread > 0)
            {
                // 掌缘和指腹分落在接触长轴两端。按机台模型折算手长约 185 mm，掌宽约 83 mm。
                var axis = Vector3.Normalize(arm.PalmAxis);
                fingers = Vector3.Normalize(Vector3.Lerp(fingers, axis, spread));
                wrist = Vector3.Lerp(wrist, next - axis * (.185f / CabinetModel.MetersPerUnit - .38f) + .024f * n, spread);
            }
            palm = next;
        }
        // 在最终腕位上重接等长的上下臂，沿用避让选定的肘部弯曲方向。
        if (wrist != arm.Wrist)
        {
            var reach = wrist - shoulder;
            var maxReach = 2 * PlayerMotion.ArmSegment - .01f;
            if (reach.LengthSquared() > maxReach * maxReach)
                shoulder = wrist - Vector3.Normalize(reach) * maxReach;
            var pole = arm.Elbow - (arm.Shoulder + arm.Wrist) * .5f;
            // 从下沿向外上方爬升时先沉肘，前臂从掌根下方托上来，避免横伸前臂再折腕。
            var local = PanelSpace.Local(arm.PalmAxis);
            var climb = Math.Clamp(side * local.X * 2, 0, 1) * Math.Clamp(local.Y * 2, 0, 1)
                * Math.Clamp(-PanelSpace.Local(palm).Y, 0, 1);
            pole = Vector3.Lerp(pole, -Vector3.UnitY, climb);
            elbow = PlayerMotion.Bend(shoulder, wrist, pole, PlayerMotion.ArmSegment);
            LimitWrist(palm, ref wrist, ref elbow, ref shoulder);
        }
        var across = Vector3.Normalize(Vector3.Cross(fingers, outward ?? PanelSpace.Normal)) * (outward.HasValue ? -side : side);
        var normal = outward ?? Vector3.Cross(across * side, fingers);
        // 指根形成掌弓。中指侧摆最小，放松时无名指和小指收得更多。
        var index = Finger(indexGoal, targets.Index.W, -.102f, .294f, 2.38f, -.45f, .80f, -.39f, .14f);
        var middleFinger = Finger(middleGoal, targets.Middle.W, -.033f, MiddleLength, ArmPose.FingerRadius, 0, 1, -.14f, .14f);
        var ringFinger = Finger(Screen(targets.Ring.AsVector3()), targets.Ring.W, .036f, .288f, 2.30f, .35f, 1.13f, -.12f, .27f);
        var littleFinger = Finger(Screen(targets.Little.AsVector3()), targets.Little.W, .103f, .232f, 2.02f, .82f, 1.28f, -.12f, .44f);

        FingerChain Finger(Vector3 goal, float weight, float offset, float length, float radius, float fan, float flex,
            float minYaw, float maxYaw)
        {
            var root = Knuckle - .022f * Math.Abs(fan);
            // 食指与中指平放时，指根的前后差为两指保留相近的屈曲余量。
            if (fan <= 0) root = float.Lerp(root, fan < 0 ? .046f : .032f, slide);
            var start = palm + across * offset + fingers * root;
            var curl = relax * flex;
            // 从对侧前臂下方收手时，无名指和小指随拇指一起回勾，贴屏时仍保持原指形。
            if (fan > 0) curl = Math.Max(curl, .32f * lift * closeHands * fan);
            var drop = float.Lerp(arm.FingerDrop + .025f * pinch, ArmPose.ContactDepth - radius * Unit, spread);
            var reach = MathF.Sqrt(length * length - drop * drop) * (Extension + .005f * spread - .30f * curl);
            var aim = start + fingers * reach - normal * (drop + .115f * curl)
                + across * (fan * (.025f * (1 - closed)) + .03f * arm.Button);
            // 划星时无名指与小指微收，不跟随食指贴屏。
            if (fan > 0) aim += slide * (.045f * normal - .012f * fingers);
            aim += targets.Inward * (.04f * normal - .035f * fingers);
            var pad = Vector3.Lerp(aim, goal, weight);
            return FingerChain.Solve(start, fingers, across, normal, pad, length, minYaw, maxYaw);
        }

        var inward = outward.HasValue ? across : -across;
        var contact = Math.Max(pinch, targets.Thumb.W);
        var thenar = palm - (.133f - .143f * targets.Inward) * fingers
            + (.095f + .016f * targets.Inward) * inward - .008f * normal;
        var thumb = FreeThumb();
        if (contact > 0)
        {
            var pressed = FingerChain.Solve(thenar, inward, fingers, normal, thumbTarget,
                .315f, -1.15f, 1.38f, thumb: true);
            thumb = thumb.Blend(pressed, contact);
        }

        FingerChain FreeThumb()
        {
            // 掌骨埋在大鱼际内，近节斜向前，末节回向食指。离面后再向掌心对收。
            var root = palm - .15f * fingers + .064f * inward - .012f * normal;
            var curl = Math.Max(.68f * relax, .32f * lift * (1 - spread));
            var close = .18f * closed + .10f * spread + .28f * closeHands;
            Vector3 Axis(float yaw, float pitch) => Vector3.Normalize(
                MathF.Cos(yaw) * fingers + MathF.Sin(yaw) * inward - pitch * normal);
            var first = root + .315f * .43f * Axis(.86f - close - .15f * curl, .035f + .24f * curl);
            var second = first + .315f * .32f * Axis(.58f - close - .32f * curl, .09f + .48f * curl);
            var tip = second + .315f * .25f * Axis(.31f - close - .53f * curl, .14f + .67f * curl);
            return new(root, first, second, tip);
        }
        return new(shoulder, elbow, wrist, palm, fingers, across, normal, index, middleFinger, ringFinger, littleFinger, thumb);
    }

    // 转掌会改变腕位。保留指腹和掌心，在肘、腕、掌三角形里把多余的腕角分给前臂。
    private static void LimitWrist(Vector3 palm, ref Vector3 wrist, ref Vector3 elbow, ref Vector3 shoulder)
    {
        const float limit = MathF.PI / 4;
        var hand = palm - wrist;
        var forearm = wrist - elbow;
        var length = hand.Length();
        if (length < 1e-6f || Vector3.Dot(hand, forearm) >= length * PlayerMotion.ArmSegment * MathF.Cos(limit)) return;
        var axis = Vector3.Normalize(palm - elbow);
        var across = hand - Vector3.Dot(hand, axis) * axis;
        var bend = across.LengthSquared() < 1e-10f ? 0 : limit;
        if (bend > 0) across = Vector3.Normalize(across);
        var tilt = MathF.Atan2(length * MathF.Sin(bend), PlayerMotion.ArmSegment + length * MathF.Cos(bend));
        wrist = palm - length * (MathF.Cos(bend - tilt) * axis + MathF.Sin(bend - tilt) * across);
        elbow = wrist - PlayerMotion.ArmSegment * (MathF.Cos(tilt) * axis - MathF.Sin(tilt) * across);
        shoulder = elbow + PlayerMotion.ArmSegment * Vector3.Normalize(shoulder - elbow);
    }
}
