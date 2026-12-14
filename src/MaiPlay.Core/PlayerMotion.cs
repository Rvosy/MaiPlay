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
    public Vector3 ShoulderAxis { get; init; } = Vector3.UnitX;
    public Vector3 PalmAxis { get; init; }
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

internal readonly record struct PlayerPose(Vector3 Chest, Vector3 Hip, ArmPose Left, ArmPose Right)
{
    public Quaternion Torso { get; init; } = Quaternion.Identity;
    public float HeadRetraction { get; init; }
    public Quaternion Pelvis { get; init; } = Quaternion.Identity;
}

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
    private const int AvoidanceHz = PlaybackSession.LogicHz / 4;
    private const float WristWidth = 22 * Unit, ElbowWidth = 42 * Unit;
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

            var samples = (int)Math.Ceiling((end - start) * AvoidanceHz);
            int lift = 0, half = 0, full = 0, up = 0, down = 0;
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
                bool Hits(Vector3 l, Vector3 r) => Overlap(Pose(focus.Center, l, r, leftButton, rightButton));
                var original = Hits(left, right);
                lift += Score(Hits(left with { Z = a.Z }, right with { Z = b.Z }));
                half += Score(Hits((left + a) / 2, (right + b) / 2));
                full += Score(Hits(a, b));
                // 空档不够来回时，可沿面板向上或向下绕开另一只手，方向整段固定。
                if (!gap.CanArc) continue;
                var offset = gap.Arc(time) * Vector3.UnitY;
                up += Score(gap.Hand == _left ? Hits(left + offset, right) : Hits(left, right + offset));
                down += Score(gap.Hand == _left ? Hits(left - offset, right) : Hits(left, right - offset));
                // 移除一帧旧冲突不足以抵消在另一处制造的冲突。
                int Score(bool collision) => collision == original ? 0 : collision ? -2 : 1;
            }
            var best = Math.Max(lift, Math.Max(half, full));
            if (Math.Max(up, down) > Math.Max(best, 0)) gap.Vertical = up > down ? 1 : -1;
            else if (best > 0) gap.Amount = best == lift ? Vector3.UnitZ : best == half ? new(.5f) : Vector3.One;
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

    public PlayerPose At(double time)
    {
        var focus = FocusAt(time);
        var pose = Sample(time);
        var width = pose.Left.Wrist.X - pose.Right.Wrist.X;
        if (width <= -WristWidth) return Follow(pose, focus, time, 0);

        // 在谱面时间上平滑扭肩幅度，避免刚擦肩或双腕同高时上下臂突然翻转。
        const int radius = 4;
        var center = time * AvoidanceHz;
        var roll = 0f;
        for (var offset = 1 - radius; offset <= radius; offset++)
        {
            var i = Math.Floor(center) + offset;
            var amount = (float)(radius - Math.Abs(center - i));
            roll += CrossingRoll(Sample(i / AvoidanceHz)) * amount;
        }
        roll *= Smooth((width + WristWidth) / (WristWidth + ElbowWidth)) / (radius * radius);
        return Follow(pose, focus, time, roll);

        PlayerPose Sample(double t) => Pose(focus.Center, _left.At(t, out var leftButton),
            _right.At(t, out var rightButton), leftButton, rightButton);
    }

    private static float CrossingRoll(PlayerPose pose)
    {
        var l = pose.Left;
        var r = pose.Right;
        var width = l.Wrist.X - r.Wrist.X;
        if (width <= 0) return 0;
        // 前臂异面直线的有向距离。投影交叉但已错层时，保持自然肘姿。
        var normal = Vector3.Cross(l.Elbow - l.Wrist, r.Elbow - r.Wrist);
        if (normal.Y <= 0) return 0;
        var separation = Vector3.Dot(l.Wrist - r.Wrist, Vector3.Normalize(normal));
        var t = width / (width + Math.Max(0, r.Elbow.X - l.Elbow.X));
        var clearance = float.Lerp(WristWidth, ElbowWidth, t);
        // 高的一侧从上方经过。同高时左臂在上，半腕宽内平滑过渡。
        var order = 2 * Smooth(1 + separation / (.5f * WristWidth)) - 1;
        return Smooth(width / ElbowWidth) * Smooth(2 * (1 - Math.Abs(separation) / clearance)) * order;
    }

    private static Vector3 TurnElbow(ArmPose arm, float roll)
    {
        // 固定腕、掌、指，绕手腕转动前臂；腕角限制为 45°，已超出时不再扩大。
        var hand = Vector3.Normalize(arm.Wrist - arm.Palm);
        var forearm = arm.Elbow - arm.Wrist;
        var direction = Vector3.Normalize(forearm + roll * (1.2f * ElbowWidth) * Vector3.UnitY);
        var limit = Math.Min(Vector3.Dot(hand, Vector3.Normalize(forearm)), MathF.Cos(MathF.PI / 4) + 1e-5f);
        var dot = Vector3.Dot(hand, direction);
        if (dot < limit)
            direction = hand * limit + MathF.Sqrt(1 - limit * limit) * Vector3.Normalize(direction - hand * dot);
        return arm.Wrist + direction * forearm.Length();
    }

    private readonly record struct Focus(Vector3 Center, float Reach, float Turn, float Height, float Support, float Cross);
    private Focus FocusAt(double time)
    {
        // 以原轨迹的前后 200 ms 预判重心。先算每拍的伸展量再平滑，连续左右出张时不反复直起身。
        var center = Vector3.Zero;
        float reach = 0, turn = 0, height = 0, support = 0, cross = 0;
        for (var i = -4; i <= 4; i++)
        {
            var t = time + i * .05;
            var left = _left.At(t, out _, false);
            var right = _right.At(t, out _, false);
            var weight = (5 - Math.Abs(i)) / 25f;
            center += (left + right) * (.5f * weight);
            var l = Math.Max(0, left.X);
            var r = Math.Max(0, -right.X);
            reach += weight * Math.Min(1, Math.Max(Math.Max(l, r), Math.Max(left.Y, right.Y) * .7f));
            turn += weight * (l - r);
            cross += weight * Math.Min(l, r);
            height += weight * (right.Y - left.Y);
            // 张开双臂覆盖高低两侧时，向较低的落点侧倾，提前为下一掌让出空间。
            var lower = (right.X - left.X) * Math.Clamp(left.Y - right.Y, -1, 1);
            support += weight * (left.X * (1 - ArmPose.Lift(left.Z)) + right.X * (1 - ArmPose.Lift(right.Z)) + lower);
        }
        return new(center, reach, turn, height, support, cross);
    }

    private PlayerPose Follow(PlayerPose pose, Focus target, double time, float roll)
    {
        var (focus, reach, turn, height, support, cross) = target;
        // 脚下站位不变，髋部小幅跟随。出张手的肩向机台送出，保留正对屏幕的视野。
        const float spine = 173 * Unit;
        var shift = Math.Clamp(focus.X * .54f + turn * .20f + support * .17f, -.9f, .9f);
        var hip = new Vector3(shift * .45f, ShoulderY + .18f - spine + .15f * focus.Y - .07f * reach, StanceDepth);
        var lean = new Vector3(shift - hip.X, 0, -.12f - .34f * reach);
        lean.Y = MathF.Sqrt(spine * spine - lean.LengthSquared());
        var chest = hip + lean;
        var up = lean / spine;
        var tilt = Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY, up), 1 + up.Y));
        var yaw = -.48f * Math.Clamp(turn + .18f * support, -1, 1);
        var torso = tilt * Quaternion.CreateFromYawPitchRoll(yaw, 0, height * .055f);
        var pelvis = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * .3f);
        var center = chest - Vector3.Transform(Vector3.UnitZ, torso) * .37f;
        var axis = Vector3.Transform(Vector3.UnitX, torso);
        ArmPose Place(ArmPose arm, int side)
        {
            // 肘腕先避开另一臂。保持上臂长度，肩关节落在最靠近转体后肩线的位置。
            var elbow = roll == 0 ? arm.Elbow : TurnElbow(arm, -side * roll);
            var anchor = center + axis * (side * 1.04f);
            var shoulder = elbow + Vector3.Normalize(anchor - elbow) * Vector3.Distance(arm.Shoulder, arm.Elbow);
            var palm = (side < 0 ? _left : _right).PalmAxisAt(time);
            return arm with { Elbow = elbow, Shoulder = shoulder, ShoulderAxis = axis, PalmAxis = palm };
        }
        return new(chest, hip, Place(pose.Left, -1), Place(pose.Right, 1))
        {
            Torso = torso, Pelvis = pelvis, HeadRetraction = .27f * Smooth(cross)
        };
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

    private sealed class Gap(HandPath hand, double start, double end, double distance, double speed)
    {
        public HandPath Hand => hand;
        public double Start => start;
        public double End => end;
        public bool CanMove => double.IsFinite(_returnTime) && _returnTime > 0;
        // 错开一只手腕的距离至少需要两段缓动。时间够回正时优先回到身体同侧。
        public bool CanArc => (end - start) * speed >= 3 * WristWidth && end - start < 2 * _returnTime;
        private readonly double _returnTime = speed > 0 ? 1.5 * distance / speed : 0;
        public Vector3 Amount { get; set; }
        public int Vertical { get; set; }

        public float Arc(double time) => ElbowWidth * Excursion(time, 1.5 * ElbowWidth / speed);

        public Vector3 Retreat(double time, Vector3 palm, Vector3 fraction) =>
            Vector3.Lerp(palm, hand.Rest, fraction * Excursion(time, _returnTime));

        private float Excursion(double time, double duration)
        {
            // 时间不足时缩短退让距离，保持进出速度连续。
            var travel = Math.Min(duration, (end - start) / 2);
            return (float)(travel / duration) * Smooth(Math.Min(time - start, end - time) / travel);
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
        private readonly List<Vector3> _palms = [];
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
                // 横掌可以先由掌缘落下。仅一侧有偏移时也能确定长轴，轴的两个方向等价。
                var palm = active ? Vector3.Zero : _palms[^1];
                if (active)
                    foreach (var part in frame.Contacts)
                        if (part is { Channel: InputChannel.Touch, RigidGroup: "palm" } && part.Offset != default)
                        {
                            var (sin, cos) = Math.SinCos(Math.Atan2(-part.Offset.Y, part.Offset.X));
                            palm = PanelSpace.World(new((float)cos, (float)sin, 0));
                            if (_palms.Count > 0 && Vector3.Dot(_palms[^1], palm) < 0) palm = -palm;
                            break;
                        }
                _palms.Add(palm);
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
                Gaps.Add(new(this, frame.Time, end, distance, available));
            }
        }

        public Vector3 PalmAxisAt(double time)
        {
            var index = _contactTimes.BinarySearch(time);
            if (index >= 0) return _palms[index];
            var next = ~index;
            var from = next > 0 ? _palms[next - 1] : Vector3.Zero;
            var to = next < _palms.Count ? _palms[next] : Vector3.Zero;
            if (from == default && to == default) return default;
            var since = next == 0 ? double.PositiveInfinity : time - _contactTimes[next - 1];
            var until = next == _palms.Count ? double.PositiveInfinity : _contactTimes[next] - time;
            // 连拍时直接换掌形，长空档则先放松、接近下一拍时再张开。
            var inContact = (~_edges.BinarySearch(time) & 1) != 0;
            if (inContact || since + until < 2 * LiftTime)
                return Vector3.Lerp(from, to, Smooth(since / (since + until)));
            return from * Smooth(1 - since / LiftTime) + to * Smooth(1 - until / LiftTime);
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
            if (gap is not null && gap.Vertical != 0)
                return palm + Vector3.UnitY * (gap.Arc(time) * gap.Vertical);
            if (gap is not null && gap.Amount != Vector3.Zero)
                return gap.Retreat(time, palm, gap.Amount);
            return Vector3.Lerp(Rest, palm, approach);
        }
    }
}
