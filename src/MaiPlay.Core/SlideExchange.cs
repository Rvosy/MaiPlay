namespace MaiPlay.Core;

/// <summary>两条长轨迎面相遇时，两手分别向外抬起，在原来一侧接住另一条轨的后半段。</summary>
internal static class SlideExchange
{
    internal static HandPlan Improve(HandPlan original, HumanMotionModel model, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (original.Diagnostics?.Movement is not { SatisfiesMotionConstraints: true, ProjectedCrossingSeconds: > 0 })
            return original;

        // 只拆分各自由一只手独立完成的单段轨，保留一笔画、分支和已有接力。
        var linked = original.Diagnostics.SlideConnections.SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        var slides = original.Strokes.Where(s => s.Technique == HandTechnique.Slide && !linked.Contains(s.NoteId)
                && original.Chart.Notes[s.NoteId].SlidePath is { IsWifi: false, Segments.Count: 1 })
            .GroupBy(s => s.NoteId).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
        var left = slides.Where(s => s.Hand == HandSide.Left).ToArray();
        var right = slides.Where(s => s.Hand == HandSide.Right).ToArray();
        var plan = original;
        int i = 0, j = 0;
        while (i < left.Length && j < right.Length)
        {
            token.ThrowIfCancellationRequested();
            var a = left[i];
            var b = right[j];
            var start = Math.Max(a.Start, b.Start);
            var end = Math.Min(a.End, b.End);
            if (end - start >= 2 * model.Geometry.JudgementRadiusMillimeters / model.PreferredSpeedMillimetersPerSecond &&
                TryExchange(plan, a, b, start, end, model, token) is { } improved)
            {
                plan = improved;
                i++;
                j++;
            }
            else if (a.End < b.End) i++;
            else j++;
        }
        return plan;
    }

    private static HandPlan? TryExchange(HandPlan plan, PlannedStroke a, PlannedStroke b, double start,
        double end, HumanMotionModel model, CancellationToken token)
    {
        var left = plan.Replay.TrackFor(a.Hand)!;
        var right = plan.Replay.TrackFor(b.Hand)!;
        var diameter = 2 * model.HandBodyRadiusMillimeters / model.Geometry.JudgementRadiusMillimeters;
        if (FindWindow(left, right, start, end, diameter) is not { } window) return null;
        var (lift, land) = window;
        var leftRelease = ReleaseIndex(left, a, Math.Max(a.End, b.End));
        var rightRelease = ReleaseIndex(right, b, Math.Max(a.End, b.End));
        if (leftRelease < 0 || rightRelease < 0) return null;

        if (Splice(left, right, leftRelease, rightRelease, -1) is not { } newLeft ||
            Splice(right, left, rightRelease, leftRelease, 1) is not { } newRight) return null;
        HandTrack[] tracks = [newLeft, newRight];
        var strokes = plan.Strokes.Select(s => s == a || s == b ? s with { End = lift } : s)
            .Append(a with { Hand = b.Hand, Start = land }).Append(b with { Hand = a.Hand, Start = land })
            .OrderBy(s => s.Start).ToArray();
        var motion = model.Analyze(tracks, strokes);
        var diagnostics = plan.Diagnostics!;
        if (!motion.SatisfiesMotionConstraints ||
            motion.ProjectedCrossingSeconds >= diagnostics.Movement.ProjectedCrossingSeconds) return null;

        var replay = new HandReplay(tracks);
        var (results, achievement, dxScore) = PlanVerification.Replay(plan.Chart, replay, token);
        var grades = plan.Results.ToDictionary(e => e.Note.Id, e => e.Grade);
        if (achievement < plan.Achievement || dxScore < plan.DXScore || results.Length != grades.Count ||
            results.Any(e => !grades.TryGetValue(e.Note.Id, out var grade) || grade != e.Grade)) return null;

        var usage = new Dictionary<string, int>(diagnostics.TechniqueUsage);
        usage["slide-exchange"] = usage.GetValueOrDefault("slide-exchange") + 2;
        return plan with
        {
            Tracks = tracks, Replay = replay, Strokes = strokes, Results = results, Achievement = achievement,
            DXScore = dxScore, Diagnostics = diagnostics with { Movement = motion, TechniqueUsage = usage }
        };

        HandTrack? Splice(HandTrack own, HandTrack other, int release, int otherRelease, int side)
        {
            var from = HumanMotionModel.PositionAt(own.Frames, lift);
            var to = plan.Replay.PoseAt(other.Hand, land)!;
            var middle = ChartPoint.Lerp(from, to.Position, .5);
            var control = middle with { X = middle.X + side * diameter };
            // 二次曲线的最大速度出现在端点。绕手要能以舒适速度完成。
            var distance = Math.Max(model.Geometry.DistanceMillimeters(from, control),
                model.Geometry.DistanceMillimeters(control, to.Position));
            if (2 * distance > (land - lift) * model.PreferredSpeedMillimetersPerSecond) return null;
            var frames = own.Frames.TakeWhile(f => f.Time < lift).ToList();
            int count = (int)Math.Ceiling((land - lift) * PlaybackSession.LogicHz);
            for (var k = 0; k < count; k++)
            {
                var t = k / (double)count;
                var point = ChartPoint.Lerp(ChartPoint.Lerp(from, control, t), ChartPoint.Lerp(control, to.Position, t), t);
                frames.Add(new(lift + (land - lift) * t, point, []));
            }
            frames.Add(new(land, to.Position, to.Contacts));
            frames.AddRange(other.Frames.Take(otherRelease + 1).SkipWhile(f => f.Time <= land));
            // 等到下一次原定出发时刻，从新的轨尾接回本手原有动作。
            frames.Add(own.Frames[release + 1] with { Position = frames[^1].Position });
            frames.AddRange(own.Frames.Skip(release + 2));
            return new(own.Hand, frames);
        }
    }

    private static int ReleaseIndex(HandTrack track, PlannedStroke stroke, double lastEnd)
    {
        var frames = track.Frames;
        for (var i = 0; i + 1 < frames.Count; i++)
        {
            if (frames[i].Time < stroke.Start || frames[i].Contacts.Count != 0) continue;
            return frames[i].Time == stroke.End && frames[i + 1].Time > lastEnd &&
                frames[i + 1].Contacts.Count == 0 ? i : -1;
        }
        return -1;
    }

    private static (double Lift, double Land)? FindWindow(HandTrack left, HandTrack right, double start,
        double end, double diameter)
    {
        // 用避碰后的真实手心位置查找唯一一次由正序到反序的交会。抬手与落手都留足一个掌宽。
        double lift = start, land = end;
        var crossed = false;
        for (var tick = (long)Math.Ceiling(start * PlaybackSession.LogicHz); tick < end * PlaybackSession.LogicHz; tick++)
        {
            var time = tick / (double)PlaybackSession.LogicHz;
            var l = HumanMotionModel.PositionAt(left.Frames, time);
            var r = HumanMotionModel.PositionAt(right.Frames, time);
            var delta = l.X - r.X;
            if (delta <= -diameter) lift = time;
            if (delta > 0 && !crossed)
            {
                if (Math.Abs(l.Y - r.Y) > Math.Sqrt(2) * diameter) return null;
                crossed = true;
            }
            if (crossed && delta <= 0) return null;
            if (delta >= diameter && land == end) land = time;
        }
        // 两条轨都须迎面运动，且交接前后各自的跟轨时间均长于离屏时间。
        if (lift - start < land - lift || end - land < land - lift ||
            HumanMotionModel.PositionAt(left.Frames, lift).X >= HumanMotionModel.PositionAt(left.Frames, land).X ||
            HumanMotionModel.PositionAt(right.Frames, lift).X <= HumanMotionModel.PositionAt(right.Frames, land).X)
            return null;
        return (lift, land);
    }
}
