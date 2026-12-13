using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

public static partial class HumanPlanner
{
    // A 区多边形并非严格旋转对称。取八区中心的平均半径，使连续转圈不随扇区抖动。
    private static readonly double ScreenRadius = Enumerable.Range(1, 8)
        .Average(i => TouchCentre($"A{i}").DistanceTo(default));

    private static double SweepRadius(InputChannel channel) =>
        channel == InputChannel.Button ? CabinetGeometry.ButtonRadius : ScreenRadius;

    private static ChartPoint SweepContact(GameplayDemand demand, int direction, InputChannel channel)
    {
        var target = SlidePath.ButtonPosition(demand.Note.StartPosition);
        var centre = Math.Atan2(target.Y, target.X);
        var radius = SweepRadius(channel);
        var area = channel == InputChannel.Button ? demand.Target : $"A{demand.Note.StartPosition}";
        var low = 0d;
        var high = Math.PI / 4;
        for (var i = 0; i < 24; i++)
        {
            var offset = (low + high) / 2;
            var p = SlidePath.Polar(centre - direction * offset, radius);
            if (Fingers(p, channel).Any(f => ContactMapper.AreasAt(channel,
                    new(p.X + f.Offset.X, p.Y + f.Offset.Y), f.Radius).Contains(area))) low = offset;
            else high = offset;
        }
        return SlidePath.Polar(centre - direction * (low - .001), radius);
    }

    // 整圈按实际键帽弧长估算，另留一个手部半径的余量给键缝阻力和起伏。
    // 这项假设只影响是否尝试内屏。保留原外键候选，实际速度、接触、误触另行核验。
    // 在同一长段中按每步速度找加速点，避免开头的慢圈掩盖后段。
    private static IEnumerable<(TechniqueCandidate Choice, Motion?[]? Screen)> RotationChoices(
        PatternSegment pattern, IReadOnlyList<TechniqueCandidate> choices, HumanMotionModel model)
    {
        foreach (var choice in choices) yield return (choice, null);
        if (pattern.Kind is not (PatternKind.Rotation or PatternKind.Stair) || pattern.Demands.Count < 8) yield break;
        var notes = pattern.Demands;
        var arc = CabinetGeometry.ButtonFaceRadius * Math.PI / 4 * model.Geometry.JudgementRadiusMillimeters;
        var limit = (arc + model.HandBodyRadiusMillimeters) / model.MaxSpeedMillimetersPerSecond;
        var screen = new Motion?[notes.Count];
        for (var first = 0; first < notes.Count;)
        {
            var end = first + 1;
            while (end < notes.Count && notes[end].Start - notes[end - 1].Start <= limit + Epsilon &&
                PatternAnalyzer.ButtonStep(notes[end - 1].Note.StartPosition, notes[end].Note.StartPosition) == pattern.Direction)
                end++;
            if (end - first >= 8)
                for (var i = first; i < end; i++)
                    screen[i] = ScreenStep(notes[i], pattern.Direction, model);
            first = end;
        }
        if (screen.All(m => m is null)) yield break;

        // 慢圈按半圈接力，入屏时可交给空手，也可以原手抬起再落。保留原候选给进退受限的段落。
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
            foreach (var swap in screen.All(m => m is not null) ? new[] { false } : [false, true])
            {
                var hands = notes.Select((d, i) => (HandSide?)(screen[i] is not null ? hand :
                    (d.Note.StartPosition <= 4) != swap ? HandSide.Right : HandSide.Left)).ToArray();
                yield return (new(swap ? "relay-crossed" : "relay", hands, pattern.Direction), screen);
            }
    }

    private static Motion ScreenStep(GameplayDemand demand, int direction, HumanMotionModel model)
    {
        var p = SweepContact(demand, direction, InputChannel.Touch);
        var t = demand.Start;
        return Prepare([new(t, p, Fingers(p, InputChannel.Touch)), new(t + Pulse, p, [])], model)
            with { Technique = "screen-rotation" };
    }

    // 入屏前决定整个动作的相位。每颗键独立改时会产生瞬时急停与再加速。
    private static IEnumerable<double> InheritRotationShift(State state, HandSide hand)
    {
        if ((hand == HandSide.Left ? state.Left : state.Right) is { Channel: InputChannel.Touch } before)
            yield return before.Start - before.Note.Time;
    }
}
