using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 只看两次实际接触之间的空档。预处理后仍在移动的星星不占手，补尾按下一次落手留时间。
internal sealed class GloveAdjustments
{
    private const double Lift = .20, Stroke = .12, Turn = .15, Exchange = .17, Return = .22;
    private const double Pair = 2 * Stroke + Turn;
    private const double Rebound = .04, Ready = .09;
    private const int CooldownNotes = 96;
    private readonly record struct Gesture(double Start, bool LeftFirst, bool Both, double DurationScale);
    private readonly List<Gesture> _gestures = [];

    public GloveAdjustments(Chart chart, HandReplay replay)
    {
        static IEnumerable<(double Start, double End)> Contacts(HandTrack track)
        {
            var frames = track.Frames;
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames[i].Contacts.Count == 0) continue;
                var start = frames[i].Time;
                while (frames[i].Contacts.Count > 0) i++;
                yield return (start, frames[i].Time);
            }
        }

        const double singleGap = 1, singleDuration = Lift + Pair + Return;
        const double bothDuration = Lift + 2 * Pair + Exchange + Return;
        const double bothGap = Rebound + bothDuration + Ready;
        double? released = null;
        double leftReady = double.NegativeInfinity, rightReady = double.NegativeInfinity;
        bool preferLeft = true;
        int note = 0;
        foreach (var contact in replay.Hands.SelectMany(h => Contacts(replay.TrackFor(h)!)).OrderBy(c => c.Start))
        {
            if (released is { } end && contact.Start >= end + singleGap &&
                end + Rebound >= Math.Min(leftReady, rightReady))
            {
                var start = end + Rebound;
                bool left = start >= leftReady, right = start >= rightReady;
                var leftFirst = left && (!right || preferLeft);
                var both = left && right && contact.Start >= end + bothGap;
                var duration = both ? bothDuration : singleDuration;
                var spare = contact.Start - (end + (both ? bothGap : singleGap));
                // 只用额外空档放慢节奏，长休止时整套动作最多延长一半。
                var scale = 1 + spare / (duration + 2 * spare);
                _gestures.Add(new(start, leftFirst, both, scale));
                preferLeft = !leftFirst;

                // 按收手后的谱面音符计数。双押各算一个，持续接触和 Slide 路径不重复计数。
                var finish = start + duration * scale;
                while (note < chart.Notes.Count && chart.Notes[note].Time <= finish) note++;
                var threshold = note + CooldownNotes - 1;
                var nextAllowed = threshold < chart.Notes.Count ? chart.Notes[threshold].Time : double.PositiveInfinity;
                if (both || leftFirst) leftReady = nextAllowed;
                if (both || !leftFirst) rightReady = nextAllowed;
            }
            released = Math.Max(released ?? contact.End, contact.End);
        }
    }

    public GloveTug At(double time)
    {
        int low = 0, high = _gestures.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (_gestures[mid].Start <= time) low = mid + 1;
            else high = mid;
        }
        if (low == 0) return default;
        var gesture = _gestures[low - 1];
        var t = (time - gesture.Start) / gesture.DurationScale;
        const double swap = Lift + Pair;
        var release = gesture.Both ? swap + Exchange + Pair : swap;
        if (t >= release + Return) return default;
        static float Ease(double x)
        {
            x = Math.Clamp(x, 0, 1);
            return (float)(x * x * (3 - 2 * x));
        }
        var weight = Ease(Math.Min(t / Lift, (release + Return - t) / Return));
        var change = gesture.Both ? Ease((t - swap) / Exchange) : 0;
        var second = gesture.Both && t >= swap + Exchange / 2;
        var elapsed = t - (second ? swap + Exchange : Lift);
        // 松开指尖，翻腕后再捏住另一面的腕口，拉动比回弹更快。
        var turn = Ease((elapsed - Stroke - .025) / (Turn - .05));
        var phase = elapsed < Pair / 2 ? elapsed : elapsed - Stroke - Turn;
        var pull = Ease(Math.Min(phase / (.4 * Stroke), (Stroke - phase) / (.6 * Stroke)));
        var grip = Ease(1 + Math.Min(phase, Stroke - phase) / .06);
        var firstTurn = second ? 1 : turn;
        var secondTurn = second ? turn : 0;
        return gesture.LeftFirst
            ? new(weight, change, grip, pull, firstTurn, secondTurn)
            : new(weight, 1 - change, grip, pull, secondTurn, firstTurn);
    }
}

// 手指与掌面在各自的局部坐标中运动。左右手共用同一处抓点，换手时先分开再翻掌。
internal readonly record struct GloveTug(float Weight, float RightRaised, float Grip, float Pull, float LeftTurn, float RightTurn)
{
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static Quaternion Orientation(Vector3 forward, Vector3 back)
    {
        var x = Vector3.Normalize(Vector3.Cross(forward, back));
        var z = Vector3.Cross(x, forward);
        return Quaternion.CreateFromRotationMatrix(new(
            x.X, x.Y, x.Z, 0, forward.X, forward.Y, forward.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }

    private Vector3 Raised(int side, out Quaternion rotation)
    {
        // 手掌略低于屏幕中心，前臂向机台伸出。翻掌绕指向旋转，掌根不绕圈。
        var f = Vector3.Normalize(new Vector3(-side * .28f, 1, -.12f));
        var turn = side > 0 ? RightTurn : LeftTurn;
        rotation = Quaternion.CreateFromAxisAngle(f, side * 2.7f * turn) * Orientation(f, new(side * .58f, 0, -1));
        return new Vector3(side * .17f, .025f, .63f) + f * (.05f * Pull);
    }

    private Vector3 Pinch(int side)
    {
        var palm = Raised(side, out var rotation);
        return palm + Vector3.Transform(new Vector3(0, -.20f, 0) + CuffDirection(side) * .12f, rotation)
            + CuffShift(side);
    }

    private Vector3 CuffDirection(int side) =>
        new Vector3(-side * .375f, 0, -1) * (1 - 2 * (side > 0 ? RightTurn : LeftTurn));

    internal Vector3 CuffShift(int side)
    {
        var raised = side > 0 ? RightRaised : 1 - RightRaised;
        if (raised == 0 || Grip == 0) return default;
        Raised(side, out var rotation);
        return Vector3.Transform(CuffDirection(side) * (.04f * Pull) - Y * (.115f * Pull), rotation) * (Grip * raised);
    }

    internal HandRig Apply(HandRig live, int side)
    {
        if (Weight == 0) return live;
        float raised = side > 0 ? RightRaised : 1 - RightRaised;
        var high = Raised(side, out var open);
        var grasp = Orientation(Vector3.Normalize(new Vector3(-side, .32f, -.23f)), Z);
        var graspOffset = new Vector3(-side * .11f, .164f, -.18f);
        var low = Pinch(-side) - Vector3.Transform(graspOffset, grasp);
        var palm = Vector3.Lerp(live.Palm, Vector3.Lerp(low, high, raised), Weight);
        palm.X += side * Weight * (1 - Grip) * (.18f + .52f * raised * (1 - raised));
        var original = Orientation(live.Forward, live.Normal);
        var orientation = Quaternion.Slerp(original, Quaternion.Slerp(grasp, open, raised), Weight);
        var turn = orientation * Quaternion.Conjugate(original);
        Vector3 Rotate(Vector3 point) => palm + Vector3.Transform(point - live.Palm, turn);
        var f = Vector3.Transform(Y, orientation);
        var n = Vector3.Transform(Z, orientation);
        var across = side * Vector3.Transform(X, orientation);
        var wrist = Vector3.Lerp(Rotate(live.Wrist), palm - PlayerMotion.PalmLength * f, Weight);
        var pole = Vector3.Lerp(live.Elbow - (live.Wrist + live.Shoulder) / 2, new(side, -1.25f, -.35f), Weight);
        var elbow = PlayerMotion.Bend(live.Shoulder, wrist, pole, PlayerMotion.ArmSegment);
        var hold = Grip * (1 - raised);
        var center = palm + Vector3.Transform(graspOffset, orientation);
        var curl = 1 - raised;
        var weight = Weight;
        FingerChain Finger(FingerChain finger, float offset, float length, float fold, bool index = false)
        {
            var root = palm + offset * across + .03f * f;
            var tip = root + length * ((.98f - .57f * fold * curl) * f - (.12f + .57f * fold * curl) * n)
                + offset * .26f * raised * across;
            if (index) tip = Vector3.Lerp(tip, center + .04f * across, hold);
            return Blend(finger, FingerChain.Solve(root, f, across, n, tip, length, -.32f, .32f));
        }
        FingerChain Blend(FingerChain source, FingerChain target)
        {
            if (weight == 1) return target;
            var rotated = new FingerChain(Rotate(source.Base), Rotate(source.First), Rotate(source.Second), Rotate(source.Tip));
            return rotated.Blend(target, weight);
        }
        var thumbRoot = palm - .08f * f - .1f * across - .02f * n;
        var thumbGoal = Vector3.Lerp(thumbRoot + .21f * f - .18f * across - .095f * n,
            center - .04f * across, hold);
        var thumb = FingerChain.Solve(thumbRoot, -across, f, n, thumbGoal, .315f, -.5f, 1.5f, thumb: true);
        return new(live.Shoulder, elbow, wrist, palm, f, across, n,
            Finger(live.Index, -.102f, .294f, .8f, true), Finger(live.Middle, -.033f, .316f, .92f),
            Finger(live.Ring, .036f, .288f, 1), Finger(live.Little, .103f, .232f, 1.05f),
            Blend(live.Thumb, thumb));
    }
}
