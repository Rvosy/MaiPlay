using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>并行折线与重合圆弧可共享手势。按各自的判定队列核验中段进度和收尾。</summary>
internal static class SharedSlides
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var paths = plan.Chart.Notes.Where(n => n.SlidePath is { IsWifi: false }).ToArray();
        var groups = paths.Where(n => n.SlidePath!.Segments.Count > 1).GroupBy(n => Math.Round(n.EndTime, 7))
            .Concat(paths.Where(n => n.SlidePath!.Segments[0] is { Shape: "<" or ">" } s && s.Start == s.End)
                .GroupBy(n => Math.Round(n.SlideStartTime, 7)));
        foreach (var group in groups)
        {
            if (group.Count() != 2) continue;
            var a = group.First();
            var b = group.Last();
            var ids = new HashSet<int> { a.Id, b.Id };
            if (plan.Diagnostics!.SlideConnections.Any(c => ids.Contains(c.NextId) || ids.Contains(c.PreviousId)) ||
                plan.Diagnostics.CoveredDemands.Any(c => ids.Contains(c.DemandId) || c.ActionDemandIds.Any(ids.Contains))) continue;
            token.ThrowIfCancellationRequested();
            var candidate = a.SlidePath!.Segments.Count == b.SlidePath!.Segments.Count
                ? InnerCircle(plan, ids, a, b, model, token) : RoundTrip(plan, ids, a, b, model, token);
            if (candidate != null && candidate.Diagnostics!.Movement.TotalDistanceMillimeters <
                plan.Diagnostics.Movement.TotalDistanceMillimeters) plan = candidate;
        }
        return plan;
    }

    // 相邻起点、逐段同向跨三键。沿 B 圈经过每条直线的中间两区，最后一对相邻尾留给横掌。
    private static HandPlan? InnerCircle(HandPlan plan, HashSet<int> ids, ChartNote a, ChartNote b,
        HumanMotionModel model, CancellationToken token)
    {
        var p = a.SlidePath!;
        var q = b.SlidePath!;
        if (Math.Abs(a.SlideStartTime - b.SlideStartTime) > PlaybackSession.LogicStep ||
            Math.Abs(PatternAnalyzer.ButtonStep(a.StartPosition, b.StartPosition)) != 1) return null;
        var step = PatternAnalyzer.ButtonStep(p.Segments[0].Start, p.Segments[0].End);
        if (Math.Abs(step) != 3 || p.Segments.Concat(q.Segments).Any(s =>
                s.Shape != "-" || PatternAnalyzer.ButtonStep(s.Start, s.End) != step)) return null;
        var radiusTime = model.Geometry.JudgementRadiusMillimeters / model.PreferredSpeedMillimetersPerSecond;
        var tail = Math.Min(a.Duration * p.SegmentWeights[^1], b.Duration * q.SegmentWeights[^1]);
        var start = Math.Max(a.SlideStartTime, b.SlideStartTime);
        var head = ChartPoint.Lerp(p.PointAt(0), q.PointAt(0), .5);
        var from = ChartPoint.Lerp(SlidePath.ButtonPosition(p.Segments[^1].Start), SlidePath.ButtonPosition(q.Segments[^1].Start), .5);
        var to = ChartPoint.Lerp(p.PointAt(1), q.PointAt(1), .5);
        var axis = new ChartPoint(-to.Y / to.DistanceTo(default), to.X / to.DistanceTo(default));
        var angle = Math.Atan2(head.Y, head.X);
        // 多走一个扇区，让稍后到达的另一条折线也进入最后一段。
        var arc = (step * (p.Segments.Count - 1) + Math.Sign(step)) * Math.PI / 4;
        var radius = SlidePath.TouchPosition("B1").DistanceTo(default);
        var travel = Math.Max(a.EndTime - tail - start,
            Math.Abs(arc) * radius * model.Geometry.JudgementRadiusMillimeters / model.MaxSpeedMillimetersPerSecond);
        var table = SlideJudgeTables.Get(SlidePath.GetTemplate(p.Segments[^1]).Name);
        var end = a.EndTime - tail * table.TailConstant + PalmHalfLength * radiusTime;
        var resume = end - from.DistanceTo(to) * radiusTime;
        if (resume - start - travel < model.PreferredStrikeIntervalSeconds) return null;
        var count = Math.Max(2, (int)Math.Ceiling(travel * PlaybackSession.LogicHz));
        var circle = Enumerable.Range(0, count + 1).Select(i =>
            new ContactPoint(start + travel * i / count, SlidePath.Polar(angle + arc * i / count, radius))).ToArray();
        var finish = ContactFrames([new(resume, from, axis), new(end, to, axis)], InputChannel.Touch, 0);
        var hand = to.X < 0 ? HandSide.Left : HandSide.Right;
        HandFrame[] path = [.. ContactFrames(circle, InputChannel.Touch, 0), .. finish];
        var tracks = TechniqueVerification.Join(plan, ids, h => h == hand ? path : null, model);
        if (tracks == null) return null;
        bool Waiting(IReadOnlyList<SlideTrace> trace) => ids.All(id =>
            trace.LastOrDefault(t => t.NoteId == id && t.Time < resume) is { RemainingAreas: 1 or 2 } t &&
            t.Segment == p.Segments.Count - 1);
        return TechniqueVerification.Replace(plan, tracks, [
            new(a.Id, hand, start, start + travel, InputChannel.Touch, HandTechnique.Slide) { Method = "inner-circle" },
            new(a.Id, hand, resume, end, InputChannel.Touch, HandTechnique.Slide) { Method = "slide-resume" }
        ], model, token, acceptTrace: Waiting, replaced: ids, covered: [new(b.Id, [a.Id])]);
    }

    // 一条整圈和同起的往返整圈共用去程。每只手只走自己半圈，换向处不抬手。
    private static HandPlan? RoundTrip(HandPlan plan, HashSet<int> ids, ChartNote a, ChartNote b,
        HumanMotionModel model, CancellationToken token)
    {
        if (a.SlidePath!.Segments.Count > b.SlidePath!.Segments.Count) (a, b) = (b, a);
        if (a.SlidePath.Segments is not [{ Shape: "<" or ">" } ring] || ring.Start != ring.End ||
            b.SlidePath.Segments is not [var first, { Shape: "<" or ">" } back] ||
            first != ring || back.Start != back.End || back.Shape == ring.Shape ||
            Math.Abs(a.SlideStartTime - b.SlideStartTime) > 1e-7) return null;
        var radius = SlidePath.TouchPosition("A1").DistanceTo(default);
        var beat = radius * Math.PI / 4 * model.Geometry.JudgementRadiusMillimeters /
            model.PreferredSpeedMillimetersPerSecond;
        var fraction = SlideJudgeTables.Get(SlidePath.GetTemplate(ring).Name).TailConstant;
        var turn = a.EndTime - fraction * a.Duration;
        var finish = b.EndTime - fraction * b.Duration * b.SlidePath.SegmentWeights[^1];
        var start = Math.Max(a.SlideStartTime, b.SlideStartTime);
        if (turn - start < 8 * beat || finish - turn < 8 * beat) return null;
        var direction = SlidePath.GetTemplate(ring).Mirror ? -1 : 1;
        ChartPoint At(double i) => SlidePath.Polar((ring.Start - 2.5 + direction * (8 - Math.Abs(8 - i))) * Math.PI / 4, radius);
        var left = new List<HandFrame>();
        var right = new List<HandFrame>();
        var actions = new List<PlannedStroke>();
        for (int i = 0; i <= 16;)
        {
            var hand = At(i).X < 0 ? HandSide.Left : HandSide.Right;
            var last = i;
            while (last < 16 && (At(last + 1).X < 0) == (hand == HandSide.Left)) last++;
            // 速度由弧长确定，空闲时间留在两次接力之间，第一圈和返程分别对准尾判。
            var when = i == 0 ? start : last < 8 ? start + i * beat + (turn - start - 8 * beat) / 2 :
                i <= 8 ? turn - (8 - i) * beat : last < 16 ? turn + (i - 8) * beat + (finish - turn - 8 * beat) / 2 :
                finish - (16 - i) * beat;
            var frames = hand == HandSide.Left ? left : right;
            if (frames.Count > 0 && when <= frames[^1].Time) return null;
            var steps = (int)Math.Ceiling(beat * PlaybackSession.LogicHz);
            var count = (last - i) * steps;
            for (var j = 0; j <= count; j++)
            {
                var offset = (double)j / steps;
                var point = At(i + offset);
                frames.Add(new(when + beat * offset, point, Contacts(point, InputChannel.Touch, ContactProfile.Palm)));
            }
            var end = frames[^1].Time + Pulse;
            frames.Add(new(end, frames[^1].Position, []));
            actions.Add(new(b.Id, hand, when, end, InputChannel.Touch, HandTechnique.Slide) { Method = "circle-relay" });
            i = last + 1;
        }
        var tracks = TechniqueVerification.Join(plan, ids, h => h == HandSide.Left ? left : right, model);
        if (tracks == null) return null;
        return TechniqueVerification.Replace(plan, tracks, actions, model, token, replaced: ids,
            covered: [new(a.Id, [b.Id])]);
    }
}
