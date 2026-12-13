namespace MaiPlay.Core;

/// <summary>跨多个节拍重排动作后，用搜索时的谱面分段核对最终判定。</summary>
internal static class TechniqueVerification
{
    // 本地验证只能说明动作可行。替换后整谱重放，目标须全 CP，其他音符只允许保持原判或提升为 CP。
    internal static HandPlan? Replace(HandPlan plan, HandTrack[] tracks, IReadOnlyList<PlannedStroke> added,
        HumanMotionModel model, CancellationToken token, IReadOnlySet<int>? affected = null,
        Func<IReadOnlyList<SlideTrace>, bool>? acceptTrace = null)
    {
        var ids = added.Select(s => s.NoteId).ToHashSet();
        var strokes = plan.Strokes.Where(s => !ids.Contains(s.NoteId)).Concat(added).OrderBy(s => s.Start).ToArray();
        var movement = model.Analyze(tracks, strokes);
        if (!movement.SatisfiesMotionConstraints) return null;

        var replay = new HandReplay(tracks);
        var (results, achievement, dx) = PlanVerification.Replay(plan.Chart, replay, token, out var trace);
        if (acceptTrace != null && !acceptTrace(trace)) return null;
        var old = plan.Results.ToDictionary(e => e.Note.Id, e => e.Grade);
        if (results.Length != old.Count || achievement < plan.Achievement || dx < plan.DXScore) return null;
        var failed = new HashSet<int>();
        foreach (var e in results)
        {
            if (e.Grade == AchievementGrade.Perfect) continue;
            if (ids.Contains(e.Note.Id) || affected?.Contains(e.Note.Id) == true || e.Grade != old[e.Note.Id]) return null;
            failed.Add(e.Note.Id);
        }

        var diagnostics = plan.Diagnostics!;
        var usage = new Dictionary<string, int>(diagnostics.TechniqueUsage);
        foreach (var s in plan.Strokes.Where(s => ids.Contains(s.NoteId)))
        {
            if (!usage.TryGetValue(s.Method, out var count)) continue;
            if (count == 1) usage.Remove(s.Method);
            else usage[s.Method] = count - 1;
        }
        foreach (var s in added) usage[s.Method] = usage.GetValueOrDefault(s.Method) + 1;
        return plan with
        {
            Tracks = tracks, Replay = replay, Strokes = strokes, Results = results, Achievement = achievement,
            DXScore = dx, Gaps = plan.Gaps.Where(g => failed.Contains(g.NoteId)).ToArray(),
            Diagnostics = diagnostics with
            {
                Movement = movement, TechniqueUsage = usage,
                Patterns = failed.Count == plan.Errors.Count ? diagnostics.Patterns : Patterns(plan.Chart, results, token),
                CoveredDemands = diagnostics.CoveredDemands.Where(c => !ids.Contains(c.DemandId)).ToArray()
            }
        };
    }

    internal static IReadOnlyList<PatternOutcome> Patterns(Chart chart, IReadOnlyList<PlaybackEvent> results,
        CancellationToken token)
    {
        var demands = GameplayDemandCompiler.Compile(chart, token);
        var failed = results.Where(e => e.Grade != AchievementGrade.Perfect).Select(e => e.Note.Id).ToHashSet();
        return PatternAnalyzer.Analyze(demands).GroupBy(p => p.Kind)
            .Select(g => new PatternOutcome(g.Key, g.Count(), g.Count(p => p.Demands.All(d => !failed.Contains(d.Id)))))
            .ToArray();
    }
}
