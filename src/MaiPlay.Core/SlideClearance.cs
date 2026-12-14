using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>双轨在屏内相遇时交接后半段；另一手长按时让划手绕过支点。</summary>
internal static class SlideClearance
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        foreach (var error in plan.Errors)
        {
            var note = error.Note;
            if (note.SlidePath is not { IsWifi: false } || !plan.Gaps.Any(g => g.NoteId == note.Id) ||
                plan.Strokes.Any(s => s.NoteId == note.Id)) continue;
            token.ThrowIfCancellationRequested();
            var overlaps = plan.Strokes.Where(s => s.Start < note.EndTime && s.End > note.SlideStartTime).Take(2).ToArray();
            if (overlaps is not [var old]) continue;
            var partner = plan.Chart.Notes[old.NoteId];
            var pair = partner.SlidePath is { IsWifi: false };
            bool Linked(int id) => plan.Diagnostics!.SlideConnections.Any(c => c.PreviousId == id || c.NextId == id);
            if (Linked(note.Id)) continue;
            if (pair)
            {
                if (Math.Abs(note.EndTime - partner.EndTime) > PlaybackSession.LogicStep ||
                    plan.Strokes.Count(s => s.NoteId == partner.Id) != 1 || Linked(partner.Id)) continue;
            }
            else if (partner.Kind is not (NoteKind.Hold or NoteKind.TouchHold) ||
                old.Start > note.SlideStartTime || old.End < note.EndTime) continue;

            var hand = old.Hand == HandSide.Right ? HandSide.Left : HandSide.Right;
            var moving = ContactFrames(SlidePoints(note, note.Duration), InputChannel.Touch, 0);
            var fixedTrack = plan.Replay.TrackFor(old.Hand)!;
            var obstacle = pair ? ContactFrames(SlidePoints(partner, partner.Duration), InputChannel.Touch, 0) :
                fixedTrack.Frames.Where(f => f.Time >= old.Start && f.Time <= old.End).ToArray();
            var collisions = model.AnalyzeCollisions(moving, obstacle);
            if (collisions.Intervals.Count == 0) continue;

            // 预留斜掌的横向空间。实体半径、触摸半径和最终连续碰撞检查不变。
            var gap = Math.Sqrt(2) * collisions.RequiredSeparationMillimeters / model.Geometry.JudgementRadiusMillimeters;
            var sign = hand == HandSide.Left ? -1 : 1;
            var at = collisions.Intervals[0].ClosestTime;
            var start = Math.Max(note.SlideStartTime, partner.SlideStartTime);
            if (pair && (at <= start || at >= Math.Min(note.EndTime, partner.EndTime))) continue;
            var first = pair ? Exchange(moving, obstacle, at, sign, gap) :
                Bypass(moving, obstacle, collisions.Intervals, sign, gap);
            var second = pair ? Exchange(obstacle, moving, at, -sign, gap) : obstacle;
            if (model.HasCollision(first, second)) continue;

            // 同尾的独立慢双轨才尝试清前段。留出约一判定半径的尾段，
            // 两手同时收回。连接段、不同步的尾拍和长按绕行保持连续。
            if (pair && note.SlidePath.Segments.Count == 1 && partner.SlidePath!.Segments.Count == 1 &&
                !note.IsHeadless && !partner.IsHeadless)
            {
                var radiusTime = model.Geometry.JudgementRadiusMillimeters / model.PreferredSpeedMillimetersPerSecond;
                var rate = radiusTime * Math.Max(note.SlidePath.Length / note.Duration, partner.SlidePath.Length / partner.Duration);
                var resume = note.EndTime - radiusTime / rate;
                var slack = 6 * radiusTime + model.PreferredStrikeIntervalSeconds;
                if (rate <= .5 && resume > at && resume < Math.Min(note.EndTime, partner.EndTime) &&
                    (resume - start) * (1 - rate) >= slack &&
                    TryRoute(rate, resume) is { } prepared)
                {
                    plan = prepared;
                    continue;
                }
            }
            plan = TryRoute() ?? plan;

            HandPlan? TryRoute(double rate = 1, double resume = double.PositiveInfinity)
            {
                var assigned = new List<PlannedStroke>();
                double Early(double time) => time <= start ? time : start + rate * (time - start);
                HandFrame[] Route(HandFrame[] path, HandSide side, int beginId, int endId)
                {
                    var begin = new PlannedStroke(beginId, side, path[0].Time, path[^1].Time, InputChannel.Touch,
                        HandTechnique.Slide) { Method = "slide-clearance" };
                    if (!pair)
                    {
                        assigned.Add(begin);
                        return path;
                    }
                    assigned.Add(begin with { End = Early(at) });
                    var finish = begin with { Start = Early(at), NoteId = endId };
                    if (rate == 1)
                    {
                        assigned.Add(finish);
                        return path;
                    }

                    var cut = Array.FindIndex(path, f => f.Time >= resume);
                    var prefix = path[..(cut + 1)].Select(f => f with { Time = Early(f.Time) }).ToArray();
                    prefix[^1] = prefix[^1] with { Contacts = [] };
                    assigned.Add(finish with { End = prefix[^1].Time, Method = "slide-prepare" });
                    assigned.Add(finish with { Start = path[cut].Time, Method = "slide-resume" });
                    return [.. prefix, .. path[cut..]];
                }

                var a = FanSweep.Join(plan.Replay.TrackFor(hand), plan.Strokes.Where(s => s.Hand == hand), [],
                    Route(first, hand, note.Id, old.NoteId), model);
                if (a == null) return null;
                var b = pair ? FanSweep.Join(fixedTrack, plan.Strokes.Where(s => s.Hand == old.Hand && s != old),
                    [old], Route(second, old.Hand, old.NoteId, note.Id), model) : fixedTrack;
                if (b == null) return null;
                bool Waiting(IReadOnlyList<SlideTrace> trace) => assigned.Where(s => s.Method == "slide-resume").All(s =>
                    trace.LastOrDefault(t => t.NoteId == s.NoteId && t.Time < s.Start)?.RemainingAreas is 1 or 2 &&
                    trace.FirstOrDefault(t => t.NoteId == s.NoteId && t.RemainingAreas == 0)?.Time <= s.End + PlaybackSession.LogicStep);
                return TechniqueVerification.Replace(plan, hand == HandSide.Left ? [a, b] : [b, a], assigned, model,
                    token, acceptTrace: rate < 1 ? Waiting : null);
            }
        }
        return plan;
    }

    // 纵向已有距离 y 时，g - y²/(2g) 是圆弧 sqrt(g²-y²) 的平滑上界。
    // 交接后各取对方的轨迹，横向只补不足的那半份，让两手留在各自一边。
    private static HandFrame[] Exchange(HandFrame[] path, HandFrame[] partner, double at, int sign, double gap) =>
        path.Select(f =>
        {
            var p = f.Position;
            var q = HumanMotionModel.PositionAt(partner, f.Time);
            if (f.Time > at) (p, q) = (q, p);
            var y = q.Y - p.Y;
            var space = Math.Max(0, gap - y * y / (2 * gap));
            var offset = Math.Max(0, space - sign * (p.X - q.X)) / 2;
            return f with { Position = new(p.X + sign * offset, p.Y) };
        }).ToArray();

    // 长按不移动。根据划手进出冲突区的方向，沿更靠本手一侧的法线绕开。
    private static HandFrame[] Bypass(HandFrame[] path, HandFrame[] anchor,
        IReadOnlyList<HandCollisionInterval> conflicts, int sign, double gap)
    {
        var result = path.ToArray();
        foreach (var hit in conflicts)
        {
            var from = HumanMotionModel.PositionAt(path, hit.StartTime);
            var to = HumanMotionModel.PositionAt(path, hit.EndTime);
            var length = from.DistanceTo(to);
            if (length < 1e-8) continue;
            var normal = new ChartPoint((from.Y - to.Y) / length, (to.X - from.X) / length);
            if (sign * normal.X < 0) normal = new(-normal.X, -normal.Y);
            var margin = hit.EndTime - hit.StartTime;
            for (var i = 0; i < result.Length; i++)
            {
                var frame = result[i];
                if (frame.Time < hit.StartTime - margin || frame.Time > hit.EndTime + margin) continue;
                var p = frame.Position;
                var q = HumanMotionModel.PositionAt(anchor, frame.Time);
                var cross = (p.X - q.X) * normal.Y - (p.Y - q.Y) * normal.X;
                var along = (p.X - q.X) * normal.X + (p.Y - q.Y) * normal.Y;
                var offset = Math.Max(0, gap - cross * cross / (2 * gap) - along);
                result[i] = frame with { Position = new(p.X + normal.X * offset, p.Y + normal.Y * offset) };
            }
        }
        return result;
    }
}
