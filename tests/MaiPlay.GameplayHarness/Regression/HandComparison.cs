using MaiPlay.Core;

internal sealed record NoteChange(int Id, double Time, string Source, string[] Changes,
    string Before, string After, bool Regressed, bool Improved)
{
    public bool TechniqueChanged => Changes.Any(c => c is "分手" or "击打" or "扫键" or "覆盖" or "接星" or "手型");
}

internal sealed record NoteIssue(int Id, double Time, string Source, string Result);

internal sealed record ChartChange(string Key, string Title, string Path, HandSummary? Before, HandSummary After,
    string[] Failures, NoteChange[] Notes, NoteIssue[] Issues, bool MotionChanged)
{
    public int ChangedSections => Notes.Where(n => n.TechniqueChanged)
        .Select((n, index) => n.Id - index).Distinct().Count();

    public string Status => Failures.Length > 0 ? "回退" : Before == null ? "已记录" :
        !Before.IsSolved && After.IsSolved ? "新增已解" : Notes.Any(n => n.Improved) ? "改善" :
        Notes.Length > 0 || MotionChanged ? "待复核" : "无变化";
}

internal static class HandComparison
{
    internal static ChartChange Compare(HandCase item, HandSnapshot? baseline, HandSnapshot current, string path)
    {
        var failures = new List<string>();
        var changes = new List<NoteChange>();
        var after = current.Summary;
        var motionChanged = false;
        foreach (var check in item.Checks ?? [])
            if (!check.Matches(current.Notes))
                failures.Add($"#{check.First}–{check.Last} 未保留{check.Kind switch
                {
                    HandCheckKind.Alternating => "逐音交互",
                    HandCheckKind.FourKeySweeps => "如龙扫",
                    HandCheckKind.PalmPairs => "对拍",
                    HandCheckKind.SlideHandoff => "慢星换手补尾",
                    _ => throw new InvalidDataException()
                }}或判定下降");
        if (baseline != null)
        {
            var before = baseline.Summary;
            if (baseline.Notes.Length != current.Notes.Length)
                throw new InvalidDataException($"音符数不一致：{baseline.Notes.Length} → {current.Notes.Length}");
            for (var i = 0; i < current.Notes.Length; i++)
            {
                var a = baseline.Notes[i];
                var b = current.Notes[i];
                if (a.Id != i || b.Id != i || a.Kind != b.Kind || a.Time != b.Time || a.Source != b.Source)
                    throw new InvalidDataException($"#{i} 音符编号、种类、谱面时刻或原文不一致。");
                if (Difference(a, b) is { } change) changes.Add(change);
            }

            if (before.IsSolved && !after.IsSolved) failures.Add("已解变未解");
            if (before.IsExecutable && !after.IsExecutable) failures.Add("动作不可执行");
            if (after.DXScore < before.DXScore) failures.Add("DX 分下降");
            if (after.Achievement < before.Achievement) failures.Add("达成率下降");
            var lost = changes.Count(n => n.Regressed);
            if (lost > 0) failures.Add($"{lost} 音判定下降或新增缺口");
            if (after.Movement.Collisions.Count > before.Movement.Collisions.Count ||
                after.Movement.Collisions.Seconds > before.Movement.Collisions.Seconds + 1e-7)
                failures.Add("手部圆碰撞增加");
            if (after.Movement.SpeedLimitViolations > before.Movement.SpeedLimitViolations)
                failures.Add("超速段增加");
            motionChanged = MotionChanged(before, after);
        }
        var issues = current.Notes.Where(n => n.Gap || n.Grade != AchievementGrade.Perfect)
            .Select(n => new NoteIssue(n.Id, n.Time, n.Source, Describe(n))).ToArray();
        return new(item.Key, current.Title, path, baseline?.Summary, after, failures.ToArray(), changes.ToArray(), issues, motionChanged);
    }

    // 只看实际动作和接触关系。搜索候选名称、枚举顺序和浮点噪声不构成打法。
    private static NoteChange? Difference(NoteSnapshot a, NoteSnapshot b)
    {
        var tags = new List<string>();
        if (a.Grade != b.Grade) tags.Add("判定");
        if (a.Gap != b.Gap) tags.Add("缺口");
        if (!a.CoveredBy.SequenceEqual(b.CoveredBy)) tags.Add("覆盖");
        if (!a.Strokes.Select(s => s.Hand).SequenceEqual(b.Strokes.Select(s => s.Hand))) tags.Add("分手");
        if (!a.Strokes.Select(s => (s.Channel, s.Technique)).SequenceEqual(b.Strokes.Select(s => (s.Channel, s.Technique))))
            tags.Add("击打");
        if (!a.Strokes.Where(s => s.SweepFromNoteId.HasValue).Select(s => s.SweepFromNoteId)
            .SequenceEqual(b.Strokes.Where(s => s.SweepFromNoteId.HasValue).Select(s => s.SweepFromNoteId)))
            tags.Add("扫键");
        if (Link(a.Connection) != Link(b.Connection)) tags.Add("接星");
        if (a.Strokes.Length == b.Strokes.Length && !a.Strokes.Select(s => s.Contact).SequenceEqual(b.Strokes.Select(s => s.Contact)))
            tags.Add("手型");
        static bool Shifted(double x, double y) => Math.Abs(x - y) >= PlaybackSession.LogicStep - 1e-9;
        if ((a.Strokes.Length == b.Strokes.Length && a.Strokes.Zip(b.Strokes).Any(pair =>
                Shifted(pair.First.Start, pair.Second.Start) || Shifted(pair.First.End, pair.Second.End))) ||
            (a.Connection != null && b.Connection != null && Shifted(a.Connection.ContactGapSeconds, b.Connection.ContactGapSeconds)))
            tags.Add("时机");
        if (tags.Count == 0) return null;
        return new(b.Id, b.Time, b.Source, tags.ToArray(), Describe(a), Describe(b),
            Rank(a.Grade) > Rank(b.Grade) || !a.Gap && b.Gap,
            Rank(a.Grade) < Rank(b.Grade) || a.Gap && !b.Gap);
    }

    private static int Rank(AchievementGrade grade) => grade switch
    {
        AchievementGrade.Perfect => 7,
        AchievementGrade.FastPerfect2nd or AchievementGrade.LatePerfect2nd => 6,
        AchievementGrade.FastPerfect3rd or AchievementGrade.LatePerfect3rd => 5,
        AchievementGrade.FastGreat or AchievementGrade.LateGreat => 4,
        AchievementGrade.FastGreat2nd or AchievementGrade.LateGreat2nd => 3,
        AchievementGrade.FastGreat3rd or AchievementGrade.LateGreat3rd => 2,
        AchievementGrade.FastGood or AchievementGrade.LateGood => 1,
        _ => 0
    };

    private static string Link(SlideConnectionOutcome? link) => link switch
    {
        null => "",
        { Continuous: true } => $"接 #{link.PreviousId} 一笔画",
        { IsRelay: true } => $"接 #{link.PreviousId} 换手",
        { PreviousHand: null } or { NextHand: null } => $"接 #{link.PreviousId} 无独立动作",
        _ => $"接 #{link.PreviousId} 同手断触"
    };

    private static string Describe(NoteSnapshot note)
    {
        var parts = note.Strokes.Select(s =>
        {
            var hand = s.Hand == HandSide.Left ? "左" : "右";
            var channel = s.Channel == InputChannel.Button ? "外键" : "内屏";
            var action = s.SweepFromNoteId is int from ? $"续扫#{from}" :
                s.Technique == HandTechnique.Slide ? "划星" : s.Technique == HandTechnique.Rotation ? "起扫" : "落手";
            return $"{hand}{channel}{s.Contact}{action} {s.Start:F3}–{s.End:F3}";
        }).ToList();
        if (note.CoveredBy.Length > 0) parts.Add($"由 #{string.Join(", #", note.CoveredBy)} 带到");
        if (note.Connection is { } link) parts.Add($"{Link(link)} · 间隔 {link.ContactGapSeconds * 1000:F1} ms");
        if (note.Gap) parts.Add("缺口");
        if (parts.Count == 0) parts.Add("无独立动作");
        var grade = note.Grade.ToString();
        parts.Add(note.Grade switch
        {
            AchievementGrade.Perfect => "Critical Perfect",
            AchievementGrade.TooFast or AchievementGrade.Miss => grade,
            _ => grade.Replace("Fast", "Fast ").Replace("Late", "Late ").Replace("2nd", " 2nd").Replace("3rd", " 3rd")
        });
        if (note.Grade != AchievementGrade.Perfect && note.Reason.Length > 0) parts.Add(note.Reason);
        return string.Join(" · ", parts);
    }

    private static bool MotionChanged(HandSummary before, HandSummary after)
    {
        var a = before.Movement;
        var b = after.Movement;
        return Math.Abs(a.LeftDistanceMillimeters - b.LeftDistanceMillimeters) > 1e-5 ||
            Math.Abs(a.RightDistanceMillimeters - b.RightDistanceMillimeters) > 1e-5 ||
            Math.Abs(a.PeakSpeedMillimetersPerSecond - b.PeakSpeedMillimetersPerSecond) > 1e-5 ||
            Math.Abs(a.ProjectedCrossingSeconds - b.ProjectedCrossingSeconds) > 1e-7 ||
            a.ProjectedCrossingCount != b.ProjectedCrossingCount || a.DirectionReversalCount != b.DirectionReversalCount ||
            a.PeakLeftActionsPerSecond != b.PeakLeftActionsPerSecond || a.PeakRightActionsPerSecond != b.PeakRightActionsPerSecond ||
            a.SpeedLimitViolations != b.SpeedLimitViolations || !a.Collisions.Intervals.SequenceEqual(b.Collisions.Intervals) ||
            before.OverlapSamples != after.OverlapSamples || before.FirstOverlapSample != after.FirstOverlapSample;
    }
}
