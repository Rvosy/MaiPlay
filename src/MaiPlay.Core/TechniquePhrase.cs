namespace MaiPlay.Core;

/// <summary>段内节奏由谱面确定。搜索可以调整落点时刻，不能靠时移把交互或连续扫键拆掉。</summary>
internal sealed class TechniquePhrase
{
    private const double Epsilon = 1e-8;
    private readonly IReadOnlyList<TechniqueCandidate> _normal;
    private readonly IReadOnlyList<TechniqueCandidate> _recovery;

    public ButtonStep[] Steps { get; }

    public TechniquePhrase(PatternSegment segment, HumanMotionModel model, IReadOnlyDictionary<int, HandContinuity> links)
    {
        var fast = IsFastSweep(segment);
        var demands = segment.Demands;
        // 1…8 已覆盖八键，但只有七步，会被识别成 Stair。跳键和双列各自保留原来的接法。
        var circle = fast && demands.Count >= 8 &&
            demands.Zip(demands.Skip(1)).All(p => Math.Abs(Step(p.First, p.Second)) == 1);
        Steps = new ButtonStep[demands.Count];
        for (var i = 0; i < demands.Count; i++)
        {
            var opensPair = segment.Kind == PatternKind.ChordStream && i + 1 < demands.Count &&
                Math.Abs(demands[i + 1].Start - demands[i].Start) < Epsilon;
            var relay = segment.Kind == PatternKind.SweepRelay && i > 0 && i < demands.Count - 1;
            var startsSweep = relay && i % 4 == 1;
            var continues = circle && i > 0 || relay && !startsSweep;
            Steps[i] = new(segment.Kind is PatternKind.Trill or PatternKind.Anchor, continues ? demands[i - 1] : null, opensPair,
                links.GetValueOrDefault(demands[i].Id), startsSweep);
        }

        _normal = TechniqueCandidates.Create(segment, model.PreferredStrikeIntervalSeconds, fast, false);
        _recovery = fast ? TechniqueCandidates.Create(segment, model.PreferredStrikeIntervalSeconds, fast, true) : _normal;
    }

    public IReadOnlyList<TechniqueCandidate> Candidates(bool recovery) => recovery ? _recovery : _normal;

    internal static bool IsFastSweep(PatternSegment segment) =>
        segment.Kind is PatternKind.Stair or PatternKind.Rotation &&
        segment.Demands.Zip(segment.Demands.Skip(1)).All(p =>
            (p.Second.Start - p.First.Start) / Math.Abs(Step(p.First, p.Second)) <= HumanMotionModel.FastSweepIntervalSeconds + Epsilon);

    private static int Step(GameplayDemand from, GameplayDemand to) =>
        PatternAnalyzer.ButtonStep(from.Note.StartPosition, to.Note.StartPosition);
}

internal readonly record struct ButtonStep(bool Alternating, GameplayDemand? SweepFrom, bool OpensPair, HandContinuity Beat, bool StartsSweep)
{
    public double StrikeCost(HumanMotionModel model, GameplayDemand demand, double start,
        ChartNote? previous, double previousStart, bool sameSegment, bool continues)
    {
        var cost = !continues && SweepFrom is { } from ? model.RepetitionCost(demand.Start - from.Start) : 0;
        if (previous is not { Kind: NoteKind.Tap } || demand.Note.Kind != NoteKind.Tap) return cost;
        var nominal = demand.Start - previous.Time;
        if (nominal <= 1e-8) return cost;
        var interval = Math.Min(start - previousStart, nominal);
        // 相邻两拍都需要双手各落一次，交换键位无法让任何一只手多休息。
        // 共同的击打负荷不影响分手排序，实际横移、时移和姿态仍逐手计价。
        if (Beat.PreviousPairedTime == previous.Time) return cost;
        // 交互和跨段快速折返都要重新抬手。连续扫过的键不额外计一次击打。
        var rapidReturn = !continues && Beat.ReturnFrom == previous.Id &&
            2 * nominal <= model.PreferredStrikeIntervalSeconds + 1e-8;
        if (Alternating && sameSegment || rapidReturn)
        {
            var excess = Math.Max(0, model.PreferredStrikeIntervalSeconds / interval - 1);
            return cost + 3 * excess * excess;
        }
        return previous.StartPosition == demand.Note.StartPosition ? cost + model.RepetitionCost(interval) : cost;
    }
}
