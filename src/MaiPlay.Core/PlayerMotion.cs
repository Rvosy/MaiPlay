using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>操作面板以判定圈中心为轴向后倾斜。倾角为侧视图估算值。</summary>
internal static class PanelSpace
{
    private const float Tilt = 12 * MathF.PI / 180;
    private static readonly Matrix4x4 Rotation = Matrix4x4.CreateRotationX(-Tilt);
    public static Vector3 World(Vector3 local) => Vector3.Transform(local, Rotation);
    public static Vector3 Local(Vector3 world) => Vector3.Transform(world, Matrix4x4.Transpose(Rotation));
    public static readonly Vector3 Normal = World(Vector3.UnitZ);
}

internal readonly record struct ArmPose(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Palm)
{
    internal const float ContactDepth = .085f, LiftHeight = .32f;
    internal const float FingerLength = .219f, FingerRadius = 2.45f, ButtonLift = .025f;
    public float Button { get; init; }
    public float FingerDrop => float.Lerp(.032f, ContactDepth + ButtonLift - FingerRadius * PlayerMotion.Unit, Button);
    public static float Lift(float depth) => Math.Clamp((depth - ContactDepth) / LiftHeight, 0, 1);

    public Vector3 FingerDirection
    {
        get
        {
            var hand = Palm - Wrist;
            var n = PanelSpace.Normal;
            var depth = Vector3.Dot(Palm, n) - Button * ButtonLift;
            // 落掌时指尖沿着面板，抬起后顺着手腕向前放松。
            return Vector3.Normalize(hand - n * Vector3.Dot(hand, n) * (1 - .8f * Lift(depth)));
        }
    }
}

internal readonly record struct PlayerPose(Vector3 Chest, Vector3 Hip, ArmPose Left, ArmPose Right);

/// <summary>世界坐标以判定半径为单位，Y 向上，Z 从机台指向玩家。所有取样只依赖谱面时间。</summary>
internal sealed class PlayerMotion
{
    internal const float Unit = .0137f;
    internal const float ShoulderY = -5.06f + (468 - 134) * Unit;
    internal const float StanceDepth = 2.63f;
    internal const float ArmSegment = 1.34f;
    internal const float PalmLength = .264f;
    private const float ReachBeforeLean = 2 * ArmSegment - .06f;
    private const float ReachBeforeShoulder = 2 * ArmSegment - .02f;
    private readonly HandPath _left, _right;

    public PlayerMotion(HandReplay replay)
    {
        _left = new(replay.TrackFor(HandSide.Left), -1);
        _right = new(replay.TrackFor(HandSide.Right), 1);
        if (replay.Hands.Count < 2) return;

        // 优先让时间充裕的一侧退开。整段离屏只做一次选择，避免逐帧避让引起抖动。
        foreach (var gap in _left.Gaps.Concat(_right.Gaps).OrderByDescending(g => g.End - g.Start))
        {
            var other = gap.Hand == _left ? _right : _left;
            var start = Math.Max(gap.Start, other.First);
            var end = Math.Min(gap.End, other.Last);
            if (start >= end || !gap.CanMove) continue;

            var samples = (int)Math.Ceiling((end - start) * (PlaybackSession.LogicHz / 4));
            int lift = 0, half = 0, full = 0;
            for (var i = 0; i < samples; i++)
            {
                var time = start + (i + .5) * (end - start) / samples;
                var left = _left.At(time, out var leftButton);
                var right = _right.At(time, out var rightButton);
                var a = gap.Hand == _left ? gap.Retreat(time, left, Vector3.One) : left;
                var b = gap.Hand == _right ? gap.Retreat(time, right, Vector3.One) : right;
                const float clearance = 2 * (PalmLength + 21 * PlayerMotion.Unit);
                if (right.X - left.X > clearance && b.X - a.X > clearance) continue;

                var focus = FocusAt(time);
                bool Hits(Vector3 l, Vector3 r) => Overlap(Pose(focus, l, r, leftButton, rightButton));
                var original = Hits(left, right);
                lift += Score(Hits(left with { Z = a.Z }, right with { Z = b.Z }));
                half += Score(Hits((left + a) / 2, (right + b) / 2));
                full += Score(Hits(a, b));
                // 移除一帧旧冲突不足以抵消在另一处制造的冲突。
                int Score(bool collision) => collision == original ? 0 : collision ? -2 : 1;
            }
            var best = Math.Max(lift, Math.Max(half, full));
            if (best > 0) gap.Amount = best == lift ? Vector3.UnitZ : best == half ? new(.5f) : Vector3.One;
        }
    }

    // 用从前臂到指尖的一串球近似 DrawArm 的轮廓，包含掌心错开但前臂相交的姿势。
    internal static bool Overlap(PlayerPose pose)
    {
        Span<Vector4> left = stackalloc Vector4[8], right = stackalloc Vector4[8];
        Points(pose.Left, left);
        Points(pose.Right, right);
        foreach (var a in left)
            foreach (var b in right)
                if (Vector3.DistanceSquared(a.AsVector3(), b.AsVector3()) < (a.W + b.W) * (a.W + b.W)) return true;
        return false;

        static void Points(ArmPose arm, Span<Vector4> points)
        {
            for (int i = 0; i <= 4; i++)
                points[i] = new(Vector3.Lerp(arm.Wrist, arm.Elbow, i / 4f), (11 + i * 2.5f) * PlayerMotion.Unit);
            points[5] = new(Vector3.Lerp(arm.Wrist, arm.Palm, .5f), 10 * PlayerMotion.Unit);
            points[6] = new(arm.Palm, 11 * PlayerMotion.Unit);
            points[7] = new(arm.Palm + .15f * arm.FingerDirection, 9 * PlayerMotion.Unit);
        }
    }

    public PlayerPose At(double time) => Pose(FocusAt(time), _left.At(time, out var leftButton),
        _right.At(time, out var rightButton), leftButton, rightButton);

    private Vector3 FocusAt(double time)
    {
        // 躯干始终跟随原谱面轨迹，避免避让传到前后相邻的动作。
        Vector3 focus = default;
        for (var i = -4; i <= 4; i++)
        {
            var t = time + i * .05;
            focus += (_left.At(t, out _, false) + _right.At(t, out _, false)) * ((5 - Math.Abs(i)) / 50f);
        }
        return focus;
    }

    private static PlayerPose Pose(Vector3 focus, Vector3 left, Vector3 right, float leftButton, float rightButton)
    {
        var neutral = new Vector3(0, PlayerMotion.ShoulderY + .18f, StanceDepth - .12f);
        var chest = neutral + new Vector3(focus.X * .55f, focus.Y * .22f, 0);
        var hip = new Vector3(chest.X * .42f, chest.Y - 173 * PlayerMotion.Unit, StanceDepth);

        // 远端和交叉动作先向机台倾身，避免直接拉长手臂。
        var (lp, lw) = Hand(left, -1, leftButton);
        var (rp, rw) = Hand(right, 1, rightButton);
        chest.Z = Math.Clamp(Math.Min(Reach(lw, -1), Reach(rw, 1)), StanceDepth - .53f, chest.Z);
        return new(chest, hip, Solve(lp, lw, -1) with { Button = leftButton }, Solve(rp, rw, 1) with { Button = rightButton });

        Vector3 Shoulder(int side, float button = 0) => Vector3.Lerp(chest, neutral, button) + new Vector3(side * 1.04f, 0, -.37f);
        float Reach(Vector3 wrist, int side)
        {
            var delta = Shoulder(side) - wrist;
            return wrist.Z + .37f + MathF.Sqrt(Math.Max(0, ReachBeforeLean * ReachBeforeLean - delta.X * delta.X - delta.Y * delta.Y));
        }
        (Vector3 Palm, Vector3 Wrist) Hand(Vector3 local, int side, float button)
        {
            // 先估算肘位，再沿前臂方向放置手腕。悬空时自然伸展，接触时手掌逐渐贴向面板。
            var palm = PanelSpace.World(local);
            var guide = Vector3.Normalize(new Vector3((local.X - side * 1.2f) * .72f,
                Math.Max(.4f, .86f + local.Y * .4f), 0));
            var estimate = PanelSpace.World(local + .18f * Vector3.UnitZ - .19f * guide);
            // 键上手型以自然站位定向，避免另一只手或躯干的晃动拖动已按住的手。
            var elbow = Elbow(Shoulder(side, button), estimate, side);
            var approach = PanelSpace.Local(Vector3.Normalize(palm - elbow));
            float lift = ArmPose.Lift(local.Z);
            var direction = approach + guide * float.Lerp(.95f, .35f, lift);
            // 低位交叉时也保留朝上的分量，避免指尖与面板垂直导致掌背翻转。
            direction.Y = Math.Max(direction.Y, .25f);
            direction.Z = Math.Min(direction.Z, -.32f);
            // 外键坐标表示指腹中心。沿手指在面板上的方向反推掌心，低位键也保留手腕朝向。
            if (button > 0)
            {
                var tangent = Vector3.Normalize(direction with { Z = 0 });
                palm += button * (ArmPose.ButtonLift * PanelSpace.Normal - ArmPose.FingerLength * PanelSpace.World(tangent));
            }
            return (palm, palm - PanelSpace.World(Vector3.Normalize(direction)) * PalmLength);
        }
        static Vector3 Elbow(Vector3 shoulder, Vector3 wrist, int side) =>
            Bend(shoulder, wrist, new(side * 1.15f, -.8f, -.32f), ArmSegment);

        ArmPose Solve(Vector3 palm, Vector3 wrist, int side)
        {
            var shoulder = Shoulder(side);
            // 跨屏时肩部向前内收，肘部绕开更宽的腹部。
            float excess = Math.Max(0, Vector3.Distance(shoulder, wrist) - ReachBeforeShoulder);
            shoulder += Vector3.Normalize(wrist - shoulder) * Math.Min(excess, .55f);
            return new(shoulder, Elbow(shoulder, wrist, side), wrist, palm);
        }
    }

    // 两段等长骨骼，关节位于垂直于首尾连线的圆上。超出可达范围时优先保留手位。
    internal static Vector3 Bend(Vector3 start, Vector3 end, Vector3 pole, float length)
    {
        var axis = end - start;
        var middle = (start + end) * .5f;
        var radiusSquared = length * length - axis.LengthSquared() * .25f;
        if (radiusSquared <= 0) return middle;
        if (axis.LengthSquared() < 1e-8f) return start + Vector3.Normalize(pole) * length;
        axis = Vector3.Normalize(axis);
        var bend = pole - Vector3.Dot(pole, axis) * axis;
        if (bend.LengthSquared() < 1e-6f)
            bend = Vector3.Cross(axis, Math.Abs(axis.X) < .8f ? Vector3.UnitX : Vector3.UnitY);
        return middle + Vector3.Normalize(bend) * MathF.Sqrt(radiusSquared);
    }

    private sealed class Gap(HandPath hand, double start, double end, double duration)
    {
        public HandPath Hand => hand;
        public double Start => start;
        public double End => end;
        public bool CanMove => double.IsFinite(duration) && duration > 0;
        public Vector3 Amount { get; set; }

        public Vector3 Retreat(double time, Vector3 palm, Vector3 fraction)
        {
            // 时间不足时缩短退让距离，保持进出速度连续。
            var travel = Math.Min(duration, (end - start) / 2);
            var amount = fraction * (float)(travel / duration) * Smooth(Math.Min(time - start, end - time) / travel);
            return Vector3.Lerp(palm, hand.Rest, amount);
        }
    }

    private static float Smooth(double value)
    {
        var t = (float)Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private sealed class HandPath
    {
        private readonly HandTrack? _track;
        public Vector3 Rest { get; }
        public double First => _track!.Frames[0].Time;
        public double Last => _track!.Frames[^1].Time;
        public List<Gap> Gaps { get; } = [];
        private readonly List<double> _edges = [];
        private readonly List<double> _contactTimes = [];
        private readonly List<bool> _buttons = [];
        private const double LiftTime = .095;

        public HandPath(HandTrack? track, int side)
        {
            _track = track;
            Rest = new(side * .77f, -.64f, .62f);
            if (track is null) return;
            var model = new HumanMotionModel();
            var speed = model.PreferredSpeedMillimetersPerSecond / model.Geometry.JudgementRadiusMillimeters;
            var rest = new ChartPoint(Rest.X, -Rest.Y);
            var maximum = model.MaxSpeedMillimetersPerSecond / model.Geometry.JudgementRadiusMillimeters;
            var frames = track.Frames;
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                var active = frame.Contacts.Count > 0;
                if (!active && _edges.Count % 2 == 0) continue;
                // 离屏沿用释放前的手型。外部轨迹也允许在相邻帧直接切换触屏和外键。
                _contactTimes.Add(frame.Time);
                _buttons.Add(active ? frame.Contacts.Any(c => c.Channel == InputChannel.Button) : _buttons[^1]);
                if (active && _edges.Count % 2 == 1) continue;
                _edges.Add(frame.Time);
                if (frame.Contacts.Count > 0) continue;

                var distance = frame.Position.DistanceTo(rest);
                var available = speed;
                for (var j = i + 1; j < frames.Count; j++)
                {
                    var a = frames[j - 1];
                    var b = frames[j];
                    distance = Math.Max(distance, b.Position.DistanceTo(rest));
                    available = Math.Min(available, maximum - a.Position.DistanceTo(b.Position) / (b.Time - a.Time));
                    if (b.Contacts.Count > 0) break;
                    i = j;
                }
                var end = i + 1 < frames.Count ? frames[i + 1].Time : double.PositiveInfinity;
                // smoothstep 的峰值导数为 1.5。只使用原轨迹剩余的平面速度余量。
                distance = Math.Sqrt(distance * distance + Math.Pow(Rest.Z - ArmPose.ContactDepth, 2));
                Gaps.Add(new(this, frame.Time, end, available > 0 ? 1.5 * distance / available : 0));
            }
        }

        private float ButtonAt(double time)
        {
            var index = _contactTimes.BinarySearch(time);
            if (index >= 0) return _buttons[index] ? 1 : 0;
            var next = ~index;
            var from = next > 0 && _buttons[next - 1];
            var to = next < _buttons.Count && _buttons[next];
            if (from == to) return from ? 1 : 0;
            var since = next == 0 ? double.PositiveInfinity : time - _contactTimes[next - 1];
            var until = next == _buttons.Count ? double.PositiveInfinity : _contactTimes[next] - time;
            var away = from ? since : until;
            // 短促的按键接滑条要用满两次接触间的移动时间，避免在中点加速。
            return since + until < LiftTime ? (float)(1 - away / (since + until)) : Smooth(1 - away / LiftTime);
        }

        public Vector3 At(double time, out float button, bool retreat = true)
        {
            button = 0;
            if (_track is null) return Rest;
            var frames = _track.Frames;
            var approach = Smooth((time - frames[0].Time) / .28 + 1);
            if (approach == 0) return Rest;
            var point = HumanMotionModel.PositionAt(frames, time);
            var index = _edges.BinarySearch(time);
            Gap? gap = null;
            var lift = 0f;
            if (index < 0 && (~index % 2) == 0)
            {
                var next = ~index;
                if (retreat && next > 0) gap = Gaps[next / 2 - 1];
                var since = next == 0 ? double.PositiveInfinity : time - _edges[next - 1];
                var until = next == _edges.Count ? double.PositiveInfinity : _edges[next] - time;
                lift = ArmPose.LiftHeight * Smooth(Math.Min(since, until) / LiftTime);
            }
            button = ButtonAt(time) * approach;
            var scale = float.Lerp(1, (float)(CabinetGeometry.ButtonFaceRadius / CabinetGeometry.ButtonRadius), button);
            // 外部日志可以包含远离机台的坐标，仅在显示时限制到场景范围。
            var palm = new Vector3(Math.Clamp((float)point.X * scale, -2, 2),
                -Math.Clamp((float)point.Y * scale, -2, 2), ArmPose.ContactDepth + lift);
            if (gap is not null && gap.Amount != Vector3.Zero)
                return gap.Retreat(time, palm, gap.Amount);
            return Vector3.Lerp(Rest, palm, approach);
        }
    }
}
