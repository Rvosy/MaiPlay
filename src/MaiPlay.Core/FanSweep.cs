using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>一手守外键，另一手沿两颗滑尾的连线横扫，避开复打键对应的 A 区。</summary>
internal static class FanSweep
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (plan.AllCriticalPerfect || plan.Diagnostics is null) return plan;
        var linked = plan.Diagnostics.SlideConnections.SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        var groups = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide)
            .GroupBy(n => Math.Round(n.SlideStartTime, 7)).OrderBy(g => g.Key)
            .Select(g => g.Count() == 1 ? g.Single() : null).ToArray();
        foreach (var (a, b) in groups.Zip(groups.Skip(1)))
        {
            token.ThrowIfCancellationRequested();
            // 同起的双滑、接力和一笔画不拆。两尾互为对径，公共星头在这条直径的法线上。
            if (a?.SlidePath?.Segments is not [{ Shape: "-" }] || b?.SlidePath?.Segments is not [{ Shape: "-" }] ||
                a.StartPosition != b.StartPosition || Math.Abs(a.EndPosition - b.EndPosition) != 4 ||
                Math.Abs(a.StartPosition - a.EndPosition) is not (2 or 6) ||
                b.SlideStartTime > a.EndTime + HeadJudgements.EarlyInputWindow ||
                linked.Contains(a.Id) || linked.Contains(b.Id)) continue;

            var improved = TrySweep(plan, a, b, model, token);
            if (improved == plan) continue;
            plan = improved;
            linked.Add(b.Id);
            if (plan.AllCriticalPerfect) break;
        }
        return plan;
    }

    private static HandPlan TrySweep(HandPlan plan, ChartNote a, ChartNote b, HumanMotionModel model,
        CancellationToken token)
    {
        bool Slide(int id) => id == a.Id || id == b.Id;
        var diagnostics = plan.Diagnostics!;
        var old = plan.Strokes.Where(s => Slide(s.NoteId)).ToArray();
        if (old.DistinctBy(s => s.NoteId).Count() != old.Length ||
            diagnostics.CoveredDemands.Any(c => c.ActionDemandIds.Any(Slide))) return plan;

        var buttons = plan.Strokes.Where(s => s.Channel == InputChannel.Button &&
            plan.Chart.Notes[s.NoteId].StartPosition == a.StartPosition &&
            plan.Chart.Notes[s.NoteId].Time >= a.Time &&
            plan.Chart.Notes[s.NoteId].Time <= b.EndTime + HeadJudgements.EarlyInputWindow).ToArray();
        if (buttons.Length < 2 || buttons.Any(s => s.Hand != buttons[0].Hand) ||
            !buttons.Any(s => plan.Chart.Notes[s.NoteId].Time >= a.SlideStartTime)) return plan;
        var hand = buttons[0].Hand == HandSide.Left ? HandSide.Right : HandSide.Left;
        if (old.Any(s => s.Hand != hand)) return plan;

        // 只有这两轨自身未解，或实际的 A 区触摸抢走了另一手的复打，才值得改变正攻手顺。
        // A 区也可能在 CP 窗内抢先消耗一拍，让原外键提前触发再下一拍。
        var repeated = plan.Results.Where(e => buttons.Any(s => s.NoteId == e.Note.Id)).ToArray();
        if (!plan.Errors.Any(e => Slide(e.Note.Id)) && repeated.All(e => e.Grade == AchievementGrade.Perfect))
            return plan;
        var early = PlannerTimingFeedback.EarlyButtonContacts(plan, repeated)
            .Where(e => Slide(e.Action.NoteId))
            .Select(e => e.Button.Id).ToHashSet();
        if (early.Count == 0 && !plan.Errors.Any(e => Slide(e.Note.Id))) return plan;

        early.UnionWith(repeated.Where(e => e.Grade != AchievementGrade.Perfect).Select(e => e.Note.Id));
        var start = a.SlideStartTime + a.Duration / 2;
        var end = b.SlideStartTime + b.Duration / 2;
        if (end - start < PlaybackSession.LogicStep) return plan;
        // 沿尾径各退一个掌宽，向公共星头平移一个掌半径。只使用普通的单掌接触面。
        var palm = Contacts(default, InputChannel.Touch, ContactProfile.Palm);
        var radius = palm[0].Radius;
        var normal = SlidePath.ButtonPosition(a.StartPosition, radius);
        ChartPoint Tail(int key)
        {
            var p = SlidePath.ButtonPosition(key, 1 - 2 * radius);
            return new(p.X + normal.X, p.Y + normal.Y);
        }
        HandFrame[] sweep = [new(start, Tail(a.EndPosition), palm), new(end, Tail(b.EndPosition), [])];
        var inputs = new HandReplay([new(hand, sweep)]).Events;
        var probe = new DemandCoverageProbe(plan.Chart);
        if (!probe.IsCoveredByInputs(a, inputs) || !probe.IsCoveredByInputs(b, inputs)) return plan;

        var keep = plan.Strokes.Where(s => !Slide(s.NoteId)).ToArray();
        if (Join(plan.Replay.TrackFor(hand), keep.Where(s => s.Hand == hand), old, sweep, model) is not { } track)
            return plan;
        var tracks = plan.Tracks.Where(t => t.Hand != hand).Append(track).OrderBy(t => t.Hand).ToArray();
        var middle = (start + end) / 2;
        PlannedStroke[] added =
        [
            new(a.Id, hand, start, middle, InputChannel.Touch, HandTechnique.Slide) { Method = "fan-sweep" },
            new(b.Id, hand, middle, end, InputChannel.Touch, HandTechnique.Slide) { Method = "fan-sweep" }
        ];
        return TechniqueVerification.Replace(plan, tracks, added, model, token, early) ?? plan;
    }

    internal static HandTrack? Join(HandTrack? track, IEnumerable<PlannedStroke> keep, PlannedStroke[] old,
        HandFrame[] sweep, HumanMotionModel model)
    {
        if (track is null) return null;
        // 允许把动作移交给另一只手，仅重连本手的前后落点。
        var first = old.Select(s => s.Start).DefaultIfEmpty(double.PositiveInfinity).Min();
        var last = old.Select(s => s.End).DefaultIfEmpty(double.NegativeInfinity).Max();
        if (sweep.Length > 0)
        {
            first = Math.Min(first, sweep[0].Time);
            last = Math.Max(last, sweep[^1].Time);
        }
        if (keep.Any(s => s.Start < last && s.End > first)) return null;
        var before = keep.Where(s => s.End <= first).MaxBy(s => s.End);
        var after = keep.Where(s => s.Start >= last).MinBy(s => s.Start);
        if (after?.SweepFromNoteId is not null) return null;

        var frames = track.Frames.TakeWhile(f => f.Time <= before?.End).ToList();
        if (before != null)
        {
            if (frames.Count == 0 || frames[^1].Time != before.End || frames[^1].Contacts.Count != 0) return null;
            if (sweep.Length > 0)
            {
                if (sweep[0].Time - before.End < PlaybackSession.LogicStep) return null;
                WaitUntilDeparture(sweep[0]);
            }
        }
        frames.AddRange(sweep);
        if (after != null)
        {
            var next = track.Frames.FirstOrDefault(f => f.Time == after.Start);
            if (next == null) return null;
            if (frames.Count > 0)
            {
                if (next.Time - frames[^1].Time < PlaybackSession.LogicStep) return null;
                WaitUntilDeparture(next);
            }
            frames.AddRange(track.Frames.SkipWhile(f => f.Time < after.Start));
        }
        return frames.Count < 2 ? null : new(track.Hand, frames);

        void WaitUntilDeparture(HandFrame arrival)
        {
            var rest = frames[^1];
            var departure = arrival.Time - Math.Max(PlaybackSession.LogicStep,
                model.Geometry.DistanceMillimeters(rest.Position, arrival.Position) / model.PreferredSpeedMillimetersPerSecond);
            if (departure > rest.Time) frames.Add(rest with { Time = departure });
        }
    }
}
