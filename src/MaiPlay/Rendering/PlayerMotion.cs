using System.Numerics;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal readonly record struct ArmPose(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Palm)
{
    internal const float ContactDepth = .085f, LiftHeight = .32f;
    public static float Lift(float depth) => Math.Clamp((depth - ContactDepth) / LiftHeight, 0, 1);

    public Vector3 FingerDirection
    {
        get
        {
            var hand = Palm - Wrist;
            var n = PanelSpace.Normal;
            var depth = Vector3.Dot(Palm, n);
            // 落掌时指尖沿着面板，抬起后顺着手腕向前放松。
            return Vector3.Normalize(hand - n * Vector3.Dot(hand, n) * (1 - .8f * Lift(depth)));
        }
    }
}

internal readonly record struct PlayerPose(Vector3 Chest, Vector3 Hip, ArmPose Left, ArmPose Right);

/// <summary>世界坐标以判定半径为单位，Y 向上，Z 从机台指向玩家。所有取样只依赖谱面时间。</summary>
internal sealed class PlayerMotion(HandReplay replay)
{
    internal const float StanceDepth = 2.63f;
    internal const float ArmSegment = 1.34f;
    internal const float PalmLength = .264f;
    private const float ReachBeforeLean = 2 * ArmSegment - .06f;
    private const float ReachBeforeShoulder = 2 * ArmSegment - .02f;
    private readonly HandPath _left = new(replay.TrackFor(HandSide.Left), -1);
    private readonly HandPath _right = new(replay.TrackFor(HandSide.Right), 1);

    public PlayerPose At(double time)
    {
        // 双手保持原轨迹，躯干用对称时间窗过滤短促连打，跳转和倒放也能还原姿势。
        Vector3 focus = default;
        for (var i = -4; i <= 4; i++)
        {
            var t = time + i * .05;
            focus += (_left.At(t) + _right.At(t)) * ((5 - Math.Abs(i)) / 50f);
        }
        var left = _left.At(time);
        var right = _right.At(time);
        var chest = new Vector3(focus.X * .55f, PlayerModel.ShoulderY + .18f + focus.Y * .22f, StanceDepth - .12f);
        var hip = new Vector3(chest.X * .42f, chest.Y - 173 * PlayerModel.Unit, StanceDepth);

        // 远端和交叉动作先向机台倾身，避免直接拉长手臂。
        var lw = Wrist(left, -1);
        var rw = Wrist(right, 1);
        chest.Z = Math.Clamp(Math.Min(Reach(lw, -1), Reach(rw, 1)), StanceDepth - .53f, chest.Z);
        return new(chest, hip, Solve(PanelSpace.World(left), lw, -1), Solve(PanelSpace.World(right), rw, 1));

        Vector3 Shoulder(int side) => chest + new Vector3(side * 1.04f, 0, -.37f);
        float Reach(Vector3 wrist, int side)
        {
            var delta = Shoulder(side) - wrist;
            return wrist.Z + .37f + MathF.Sqrt(Math.Max(0, ReachBeforeLean * ReachBeforeLean - delta.X * delta.X - delta.Y * delta.Y));
        }
        Vector3 Wrist(Vector3 local, int side)
        {
            // 先估算肘位，再沿前臂方向放置手腕。悬空时自然伸展，接触时手掌逐渐贴向面板。
            var palm = PanelSpace.World(local);
            var guide = Vector3.Normalize(new Vector3((local.X - side * 1.2f) * .72f,
                Math.Max(.4f, .86f + local.Y * .4f), 0));
            var estimate = PanelSpace.World(local + .18f * Vector3.UnitZ - .19f * guide);
            var elbow = Elbow(Shoulder(side), estimate, side);
            var approach = PanelSpace.Local(Vector3.Normalize(palm - elbow));
            float lift = ArmPose.Lift(local.Z);
            var direction = approach + guide * float.Lerp(.95f, .35f, lift);
            // 低位交叉时也保留朝上的分量，避免指尖与面板垂直导致掌背翻转。
            direction.Y = Math.Max(direction.Y, .25f);
            direction.Z = Math.Min(direction.Z, -.32f);
            return palm - PanelSpace.World(Vector3.Normalize(direction)) * PalmLength;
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

    private sealed class HandPath
    {
        private readonly HandTrack? _track;
        private readonly Vector3 _rest;
        private readonly List<double> _edges = [];

        public HandPath(HandTrack? track, int side)
        {
            _track = track;
            _rest = new(side * .77f, -.64f, .62f);
            if (track is null) return;
            foreach (var frame in track.Frames)
                if ((frame.Contacts.Count > 0) != (_edges.Count % 2 == 1))
                    _edges.Add(frame.Time);
        }

        public Vector3 At(double time)
        {
            if (_track is null) return _rest;
            var frames = _track.Frames;
            var approach = Smooth((time - frames[0].Time) / .28 + 1);
            if (approach == 0) return _rest;
            var point = HumanMotionModel.PositionAt(frames, time);
            var index = _edges.BinarySearch(time);
            var lift = 0f;
            if (index < 0 && (~index % 2) == 0)
            {
                var next = ~index;
                var since = next == 0 ? double.PositiveInfinity : time - _edges[next - 1];
                var until = next == _edges.Count ? double.PositiveInfinity : _edges[next] - time;
                lift = ArmPose.LiftHeight * Smooth(Math.Min(since, until) / .095);
            }
            // 外部日志可以包含远离机台的坐标，仅在显示时限制到场景范围。
            var palm = new Vector3((float)Math.Clamp(point.X, -2, 2), -(float)Math.Clamp(point.Y, -2, 2), ArmPose.ContactDepth + lift);
            return Vector3.Lerp(_rest, palm, approach);
        }

        private static float Smooth(double value)
        {
            var t = (float)Math.Clamp(value, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
