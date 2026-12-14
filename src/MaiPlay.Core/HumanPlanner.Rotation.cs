using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

public static partial class HumanPlanner
{
    // A 区多边形并非严格旋转对称。取八区中心的平均半径，使连续转圈不随扇区抖动。
    private static readonly double ScreenRadius = Enumerable.Range(1, 8)
        .Average(i => TouchCentre($"A{i}").DistanceTo(default));

    private static double SweepRadius(InputChannel channel, ChartPoint point) =>
        channel == InputChannel.Button ? CabinetGeometry.ButtonRadius : point.DistanceTo(default);

    private static void SweepArc(Span<HandFrame> frames, ChartPoint from, double start, HandFrame target,
        int direction, InputChannel channel)
    {
        var count = frames.Length;
        var angle = Math.Atan2(from.Y, from.X);
        var sweep = RotationAngle(from, target.Position, direction);
        var radius = SweepRadius(channel, from);
        var targetRadius = SweepRadius(channel, target.Position);
        for (var i = 0; i < count; i++)
        {
            var point = SlidePath.Polar(angle + direction * sweep * i / count,
                radius + (targetRadius - radius) * i / count);
            frames[i] = new(start + (target.Time - start) * i / count, point, Fingers(point, channel));
        }
    }

    // 首键从键心起手，每一拍指尖进入邻键，末拍再顺着弧线收至键心。
    internal static HandFrame[] ShortSweep(params ChartNote[] lane)
    {
        var direction = PatternAnalyzer.ButtonStep(lane[0].StartPosition, lane[1].StartPosition);
        var from = SlidePath.ButtonPosition(lane[0].StartPosition, CabinetGeometry.ButtonRadius);
        var frames = new List<HandFrame>();
        for (var i = 1; i < lane.Length; i++)
        {
            var start = lane[i - 1].Time;
            var edge = SweepContact(lane[i].StartPosition, direction, InputChannel.Button);
            var arc = new HandFrame[Math.Max(2, (int)Math.Ceiling((lane[i].Time - start) * PlaybackSession.LogicHz))];
            SweepArc(arc, from, start, new(lane[i].Time, edge, []), direction, InputChannel.Button);
            frames.AddRange(arc);
            from = edge;
        }
        var last = lane[^1];
        frames.AddRange(ContactFrames(HoldSweepPoints(last.Time, last.Time + Pulse, from, last.StartPosition, direction),
            InputChannel.Button, 0, ContactProfile.Fingertips));
        return frames.ToArray();
    }

    private static ChartPoint SweepContact(int key, int direction, InputChannel channel,
        double radius = CabinetGeometry.ButtonRadius)
    {
        var target = SlidePath.ButtonPosition(key);
        var centre = Math.Atan2(target.Y, target.X);
        var area = channel == InputChannel.Button ? key.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"A{key}";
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

    // 高速双扫若在前几拍就用完了允许的延后量，最后一拍会赶不上。
    // 从末拍按弧长倒推每对外键最晚能用的时移档，另留普通候选独立调整两列。
    private static double?[]? PairedSweepTiming(PatternSegment pattern, HumanMotionModel model)
    {
        var notes = pattern.Demands;
        var shifts = new double?[notes.Count];
        var stepTime = CabinetGeometry.ButtonRadius * Math.PI / 4 * model.Geometry.JudgementRadiusMillimeters /
            model.MaxSpeedMillimetersPerSecond;
        var latest = RefinedOffsets.Max();
        var offset = latest;
        shifts[^1] = shifts[^2] = offset;
        for (var i = notes.Count - 4; i >= notes.Count % 2; i -= 2)
        {
            int Steps(int j) => Math.Abs(PatternAnalyzer.ButtonStep(notes[j].Note.StartPosition, notes[j + 2].Note.StartPosition));
            var limit = offset + notes[i + 2].Start - notes[i].Start - Math.Max(Steps(i), Steps(i + 1)) * stepTime;
            offset = RefinedOffsets.Where(t => t <= limit + Epsilon).DefaultIfEmpty(double.NaN).Max();
            if (double.IsNaN(offset)) return null;
            shifts[i] = shifts[i + 1] = offset;
        }
        return shifts.Any(s => s < latest) ? shifts : null;
    }

    // 整圈按实际键帽弧长估算，另留一个手部半径的余量给键缝阻力和起伏。
    // 这项假设只影响是否尝试内屏。保留原外键候选，实际速度、接触、误触另行核验。
    // 在同一长段中按每步速度找加速点，避免开头的慢圈掩盖后段。
    private static IEnumerable<(TechniqueCandidate Choice, Motion?[]? Screen, double?[]? Timing)> RotationChoices(
        PatternSegment pattern, IReadOnlyList<TechniqueCandidate> choices, HumanMotionModel model, IReadOnlyList<State> beam,
        PatternSegment? next, bool refine)
    {
        foreach (var choice in choices) yield return (choice, null, null);
        var notes = pattern.Demands;
        // 双押一边是上条扫线的终点，另一边已是下一条的起点。两手要能在同一拍各自沿弧移动。
        if (pattern.Kind is PatternKind.ChordSweep or PatternKind.HoldSweep &&
            Math.Abs(notes[1].Start - notes[0].Start) < Epsilon)
        {
            foreach (var choice in choices.Where(c => c.SweepDirections != null))
            {
                var partner = notes[1];
                var hand = choice.Hands[1];
                foreach (var direction in beam.Select(s => hand == HandSide.Left ? s.Left : s.Right)
                    .Where(a => a is { Continues: true, Channel: InputChannel.Button } &&
                        PatternAnalyzer.ButtonStep(a.Note.StartPosition, partner.Note.StartPosition) == a.Direction &&
                        CanContinueSweep(a, partner, a.Direction, partner.Start))
                    .Select(a => a!.Direction).Distinct())
                {
                    var directions = choice.SweepDirections!.ToArray();
                    directions[1] = direction;
                    yield return (choice with { SweepDirections = directions }, null, null);
                }
            }
        }
        if (refine && pattern.Kind == PatternKind.ChordStream && PairedSweepTiming(pattern, model) is { } timing)
            foreach (var choice in choices.Where(c => c.SweepDirections != null))
                yield return (choice, null, timing);
        // 双扫收在一颗长按上，另一列还要同向转圈。提前从内屏起扫，避免到交界处才换面。
        if (pattern.Kind == PatternKind.ChordStream &&
            next is { Kind: PatternKind.Rotation or PatternKind.Stair, Demands.Count: >= 8 } &&
            pattern.Direction == next.Direction && pattern.SecondDirection == next.Direction)
        {
            var (held, last) = notes[^1].Note.Kind == NoteKind.Hold
                ? (notes[^1], notes.Count - 2) : (notes[^2], notes.Count - 1);
            if (held.Note.Kind != NoteKind.Hold || !PassesHold(next, held.Note.StartPosition, held.End) ||
                next.Start - notes[last].Start > HumanMotionModel.FastSweepIntervalSeconds + Epsilon ||
                PatternAnalyzer.ButtonStep(notes[last].Note.StartPosition, next.Demands[0].Note.StartPosition) != next.Direction ||
                InsideRadius(model) is not { } innerRadius) yield break;
            var moving = new Motion?[notes.Count];
            for (var i = last; i >= notes.Count % 2; i -= 2)
            {
                if (notes[i].Note.Kind != NoteKind.Tap) yield break;
                moving[i] = ScreenStep(notes[i], next.Direction, model, innerRadius, entering: i < 2 + notes.Count % 2);
            }
            foreach (var choice in choices.Where(c => c.SweepDirections != null))
                yield return (choice, moving, null);
            yield break;
        }
        if (pattern.Kind is not (PatternKind.Rotation or PatternKind.Stair) || notes.Count < 3) yield break;
        // 每步都略快于外键上限时，固定的几档时移无法给连续四键分摊余量。
        // 以整串中点对拍，沿键弧按最短可达时间逐步展开。首尾仍须在原 CP 窗内。
        var minimum = CabinetGeometry.ButtonRadius * Math.PI / 4 * model.Geometry.JudgementRadiusMillimeters /
            model.MaxSpeedMillimetersPerSecond;
        if (notes.Zip(notes.Skip(1)).All(p => p.Second.Start - p.First.Start < minimum &&
            PatternAnalyzer.ButtonStep(p.First.Note.StartPosition, p.Second.Note.StartPosition) == pattern.Direction))
        {
            var span = (notes.Count - 1) * minimum;
            var begin = (notes[0].Start + notes[^1].Start - span) / 2;
            var offsets = notes.Select((n, i) => (double?)(begin + minimum * i - n.Start)).ToArray();
            if (offsets.All(o => Math.Abs(o!.Value) <= HeadJudgements.TapCriticalWindow - PlaybackSession.LogicStep))
                foreach (var choice in choices.Where(c => c.SweepDirection != 0 && c.Hands.All(h => h == c.Hands[0])))
                    yield return (choice, null, offsets);
        }
        var arc = CabinetGeometry.ButtonFaceRadius * Math.PI / 4 * model.Geometry.JudgementRadiusMillimeters;
        var limit = (arc + model.HandBodyRadiusMillimeters) / model.MaxSpeedMillimetersPerSecond;
        // 普通连续楼梯也优先平扫。跨空键和紧接长按、滑轨的段落仍按原衔接余量切换。
        var fast = Math.Min(HumanMotionModel.FastSweepIntervalSeconds, model.PreferredStrikeIntervalSeconds / 2);
        var freeArc = notes.All(d => d.Note is { Kind: NoteKind.Tap, IsStar: false }) &&
            notes.Zip(notes.Skip(1)).All(pair =>
                PatternAnalyzer.ButtonStep(pair.First.Note.StartPosition, pair.Second.Note.StartPosition) == pattern.Direction) &&
            (next == null || next.Start - notes[^1].Start > fast ||
                next.Demands.All(d => d.Note is { Kind: NoteKind.Tap, IsStar: false }));
        if (freeArc) limit = Math.Max(limit, fast);
        // 另一手在外键定轴时，从其内侧跨过空缺的扇区，整段同手走同一半径。
        bool AroundHold(Action? held) => held is { Note.Kind: NoteKind.Hold, Channel: InputChannel.Button } &&
            PassesHold(pattern, held.Note.StartPosition, held.End);
        if (notes.Count >= 8 && beam.Any(s => AroundHold(s.Left) || AroundHold(s.Right)) && InsideRadius(model) is { } radius)
        {
            var inside = notes.Select(n => ScreenStep(n, pattern.Direction, model, radius)).ToArray();
            foreach (var hand in new[] { HandSide.Left, HandSide.Right })
                yield return (new("inside-hold", Enumerable.Repeat<HandSide?>(hand, notes.Count).ToArray(),
                    pattern.Direction), inside, null);
        }
        var screen = new Motion?[notes.Count];
        for (var first = 0; first < notes.Count;)
        {
            var end = first + 1;
            while (end < notes.Count)
            {
                // 同向扫动可途经一颗空键。按实际跨过的扇区数估算速度，经过中间区的接触仍逐帧判定。
                var steps = PatternAnalyzer.ButtonStep(notes[end - 1].Note.StartPosition,
                    notes[end].Note.StartPosition) * pattern.Direction;
                if (steps is not (1 or 2) || notes[end].Start - notes[end - 1].Start > steps * limit + Epsilon) break;
                end++;
            }
            var outside = (end - first - 1) * CabinetGeometry.ButtonRadius * Math.PI / 4 *
                model.Geometry.JudgementRadiusMillimeters;
            if (end - first >= 8 || end - first >= 3 &&
                (freeArc || outside > (notes[end - 1].Start - notes[first].Start + 2 * HeadJudgements.TapCriticalWindow) *
                model.MaxSpeedMillimetersPerSecond))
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
                yield return (new(swap ? "relay-crossed" : "relay", hands, pattern.Direction), screen, null);
            }
    }

    private static bool PassesHold(PatternSegment pattern, int key, double end) =>
        end > pattern.Start && pattern.Demands.Zip(pattern.Demands.Skip(1)).Any(pair =>
            pair.First.Start < end &&
            PatternAnalyzer.ButtonStep(pair.First.Note.StartPosition, key) == pattern.Direction &&
            PatternAnalyzer.ButtonStep(key, pair.Second.Note.StartPosition) == pattern.Direction);

    private static double? InsideRadius(HumanMotionModel model)
    {
        var radius = Math.Min(ScreenRadius, CabinetGeometry.ButtonRadius -
            2 * model.HandBodyRadiusMillimeters / model.Geometry.JudgementRadiusMillimeters);
        return radius > 0 && Enumerable.Range(1, 8).All(i => ContactMapper.AreasAt(InputChannel.Touch,
            SlidePath.ButtonPosition(i, radius), 0).Contains($"A{i}")) ? radius : null;
    }

    private static Motion ScreenStep(GameplayDemand demand, int direction, HumanMotionModel model,
        double? radius = null, bool entering = false)
    {
        // 双扫首拍从扇区中线入屏，避免提前压到另一列稍后才会扫到的邻区。
        var p = entering ? SlidePath.ButtonPosition(demand.Note.StartPosition, radius ?? ScreenRadius)
            : SweepContact(demand.Note.StartPosition, direction, InputChannel.Touch, radius ?? ScreenRadius);
        var t = demand.Start;
        return Prepare([new(t, p, Fingers(p, InputChannel.Touch)), new(t + Pulse, p, [])], model)
            with { Technique = "screen-rotation" };
    }

    // 入屏前决定整个动作的相位。每颗键独立改时会产生瞬时急停与再加速。
    private static List<double> InheritRotationShift(List<double> offsets, State state, HandSide hand)
    {
        offsets.Clear();
        if ((hand == HandSide.Left ? state.Left : state.Right) is { Channel: InputChannel.Touch } before)
            offsets.Add(before.Start - before.Note.Time);
        return offsets;
    }
}
