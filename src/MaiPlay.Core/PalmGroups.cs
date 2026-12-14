using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

internal static class PalmGroups
{
    internal static IEnumerable<(ChartPoint Mid, HandContact[] Palm, ChartNote[] Covered)> Placements(ChartNote[] targets)
    {
        var centres = targets.Select(n => TouchCentre(n.TouchArea)).ToArray();
        for (var i = 0; i < targets.Length; i++)
        for (var j = i + 1; j < targets.Length; j++)
        {
            var a = centres[i];
            var b = centres[j];
            var distance = a.DistanceTo(b);
            if (distance < 1e-8 || distance > 2 * PalmHalfLength) continue;
            var mid = ChartPoint.Lerp(a, b, .5);
            var axis = new ChartPoint((b.X - a.X) / distance, (b.Y - a.Y) / distance);
            var palm = Contacts(mid, InputChannel.Touch, ContactProfile.Palm, axis);
            var areas = palm.SelectMany(c => ContactMapper.AreasAt(c.Channel,
                new(mid.X + c.Offset.X, mid.Y + c.Offset.Y), c.Radius)).ToHashSet();
            var covered = targets.Where(n => areas.Contains(n.TouchArea)).ToArray();
            if (covered.Length < 2) continue;
            yield return (mid, palm, covered);
        }
    }

    // 连通组按原谱时刻分开计算多数。不同拍只能共用落掌，不能跨组借判。
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var groups = plan.Chart.Notes.Where(n => n.Kind is NoteKind.Touch or NoteKind.TouchHold)
            .OrderBy(n => n.Time).GroupBy(n => n.Time)
            .SelectMany(t => HeadJudgements.ConnectedGroups(t, n => n.TouchArea))
            .Where(g => g.All(n => n.Kind == NoteKind.Touch)).ToArray();
        for (var i = 0; i < groups.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var first = groups[i][0].Time;
            var areas = new HashSet<string>();
            var end = i;
            while (end < groups.Length && groups[end][0].Time - first <=
                   HeadJudgements.EarlyInputWindow + HeadJudgements.TouchCriticalWindow + HeadJudgements.BoundaryTolerance &&
                   groups[end].All(n => areas.Add(n.TouchArea))) end++;

            // 同一区的第二次落指需要新的按下沿。优先找能用一次落掌处理的最长一段。
            for (var j = end; j > i; j--)
            {
                var result = Stamp(plan, groups[i..j], model, token);
                if (result == null) continue;
                plan = result;
                i = j - 1;
                break;
            }
        }
        return plan;
    }

    private static HandPlan? Stamp(HandPlan plan, ChartNote[][] groups, HumanMotionModel model, CancellationToken token)
    {
        var notes = groups.SelectMany(g => g).ToArray();
        if (notes.Length < 2) return null;
        var ids = notes.Select(n => n.Id).ToHashSet();
        var old = plan.Strokes.Where(s => ids.Contains(s.NoteId)).ToArray();
        if (old.Length < 2 || old.Any(s => s.Technique != HandTechnique.Strike) ||
            !TechniqueVerification.SelfContained(plan, ids)) return null;
        var firstTick = Math.Ceiling(
            (notes[^1].Time - HeadJudgements.EarlyInputWindow - HeadJudgements.BoundaryTolerance) * PlaybackSession.LogicHz);
        var lastTick = Math.Floor(
            (notes[0].Time + HeadJudgements.TouchCriticalWindow + HeadJudgements.BoundaryTolerance) * PlaybackSession.LogicHz);
        if (firstTick > lastTick) return null;
        var t = Math.Round((firstTick + lastTick) / 2) * PlaybackSession.LogicStep;
        var centres = notes.Select(n => TouchCentre(n.TouchArea)).ToArray();
        var candidates = Placements(notes).Where(p => groups.All(g => g.Count(p.Covered.Contains) * 2 > g.Length))
            .OrderByDescending(p => p.Covered.Length)
            .ThenBy(p => centres.Sum(p.Mid.DistanceTo));
        foreach (var (mid, palm, hits) in candidates)
        {
            var primary = hits[0].Id;
            var covered = notes.Where(n => n.Id != primary).Select(n => new CoveredDemand(n.Id, [primary])).ToArray();
            HandFrame[] frames = [new(t, mid, palm), new(t + Pulse, mid, [])];
            foreach (var hand in old.Select(s => s.Hand).Distinct().OrderBy(h => h == HandSide.Left ? mid.X : -mid.X))
            {
                var tracks = TechniqueVerification.Join(plan, ids, h => h == hand ? frames : null, model);
                if (tracks == null) continue;
                PlannedStroke strike = new(primary, hand, t, t + Pulse, InputChannel.Touch) { Method = "cluster-touch" };
                var result = TechniqueVerification.Replace(plan, tracks, [strike], model, token, replaced: ids, covered: covered);
                if (result != null) return result;
            }
        }
        return null;
    }
}
