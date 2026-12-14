using MaiPlay.Rendering;

namespace MaiPlay.Core;

/// <summary>分手和接触确定后，利用离屏的余量回正或提前移到下一拍上方。</summary>
internal static class HandPreparation
{
    private sealed record Change(HandSide Hand, int Release, int Next, double Start, double End, HandFrame[] Air, bool Detour = false);

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var changes = new List<Change>();
        foreach (var track in plan.Tracks)
        {
            token.ThrowIfCancellationRequested();
            var frames = track.Frames;
            for (var i = 1; i < frames.Count; i++)
            {
                if (frames[i].Contacts.Count != 0 || frames[i - 1].Contacts.Count == 0) continue;
                var next = i + 1;
                while (next < frames.Count && frames[next].Contacts.Count == 0) next++;
                if (Prepare(track, i, next, model, plan.Tracks.Count == 2) is { } change) changes.Add(change);
                i = next - 1;
            }
        }
        if (changes.Count == 0) return plan;

        var before = plan.Tracks.Count == 2 ? new PlayerMotion(plan.Replay) : null;
        while (changes.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var tracks = plan.Tracks.Select(Apply).ToArray();
            if (tracks.Sum(t => (t.Frames[^1].Time - t.Frames[0].Time) * PlaybackSession.LogicHz +
                t.Frames.Count + 1) > HandReplay.MaximumSamples) return plan;
            var replay = new HandReplay(tracks);
            // 离屏不参与输入。逐事件相同才能沿用整谱判定。
            if (!replay.Events.SequenceEqual(plan.Replay.Events)) return plan;
            if (before != null)
            {
                var after = new PlayerMotion(replay);
                // 同时考虑另一只手的避让，撤销会新增穿臂的区间，再核验留下的组合。
                var retry = false;
                for (var i = changes.Count - 1; i >= 0; i--)
                {
                    var c = changes[i];
                    if (!Interferes(c, before, after)) continue;
                    // 绕行不合适时仍可按原计划直达下一拍。
                    if (c.Detour && Prepare(plan.Replay.TrackFor(c.Hand)!, c.Release, c.Next, model, false) is { } direct)
                        changes[i] = direct;
                    else
                        changes.RemoveAt(i);
                    retry = true;
                }
                if (retry) continue;
            }
            var movement = model.Analyze(tracks, plan.Strokes);
            if (!movement.SatisfiesMotionConstraints) return plan;
            return plan with { Tracks = tracks, Replay = replay, Diagnostics = plan.Diagnostics! with { Movement = movement } };
        }
        return plan;

        HandTrack Apply(HandTrack track)
        {
            var frames = new List<HandFrame>();
            var index = 0;
            foreach (var c in changes.Where(c => c.Hand == track.Hand))
            {
                while (index <= c.Release) frames.Add(track.Frames[index++]);
                frames.AddRange(c.Air);
                index = c.Next;
            }
            frames.AddRange(track.Frames.Skip(index));
            return new(track.Hand, frames);
        }
    }

    private static bool Interferes(Change c, PlayerMotion before, PlayerMotion after)
    {
        // 身体重心以当前帧前后 200ms 的手位计算，绕行可能影响这一小段相邻帧。
        var margin = c.Detour ? .2 : 0;
        var improved = false;
        for (var i = (long)Math.Ceiling((c.Start - margin) * PlaybackSession.LogicHz); i < (c.End + margin) * PlaybackSession.LogicHz; i++)
        {
            var time = i / (double)PlaybackSession.LogicHz;
            var hit = PlayerMotion.Overlap(after.At(time));
            if (!hit && !c.Detour) continue;
            var was = PlayerMotion.Overlap(before.At(time));
            if (hit && !was) return true;
            improved |= was && !hit && time >= c.Start && time < c.End;
        }
        return c.Detour && !improved;
    }

    private static Change? Prepare(HandTrack track, int i, int next, HumanMotionModel model, bool tryDetour)
    {
        var frames = track.Frames;
        var release = frames[i];
        var from = release.Position;
        var start = release.Time;
        var landing = next < frames.Count ? frames[next] : null;
        var cadence = model.PreferredStrikeIntervalSeconds;
        var rest = new ChartPoint(track.Hand == HandSide.Left ? -.77 : .77, .64);
        var gap = (landing?.Time ?? double.PositiveInfinity) - start;
        if (gap < cadence) return null;

        // 平滑起停的峰速为均速的 1.5 倍。够往返、放松和提前就位时才回正。
        double Travel(ChartPoint a, ChartPoint b) => Math.Max(cadence,
            1.5 * model.Geometry.DistanceMillimeters(a, b) / model.PreferredSpeedMillimetersPerSecond);
        var recover = Travel(from, rest);
        var home = landing == null || gap >= recover + Travel(rest, landing.Position) + 3 * cadence;
        var target = home ? rest : landing!.Position;
        var travel = Math.Min(gap, Travel(from, target));
        if (travel * PlaybackSession.LogicHz > HandReplay.MaximumSamples) return null;
        // 本来就要立刻移动的快速交接保持原时序，避免减速段提前接近另一手。
        if (!home && travel >= gap && (frames[i + 1].Position != from ||
            frames[i + 1].Time - start < ContactTrajectoryCompiler.Pulse)) return null;
        if (!home && (from == target || 1.5 * model.Geometry.DistanceMillimeters(from, target) >
            travel * model.MaxSpeedMillimetersPerSecond)) return null;

        // 双滑出口可能先原地等候再沿直线分多帧接键。保留有意安排的绕行、折返和换轨。
        // 原有帧时刻也可能参与另一只手的接触采样。
        var times = new SortedSet<double>();
        var to = landing?.Position ?? from;
        var remaining = from.DistanceTo(to);
        for (var j = i + 1; j < next; j++)
        {
            var p = frames[j].Position;
            var distance = p.DistanceTo(to);
            if (frames[j - 1].Position.DistanceTo(p) + distance > remaining + 1e-8) return null;
            remaining = distance;
            times.Add(frames[j].Time);
        }
        var end = landing?.Time ?? start + travel;
        var prepare = home && landing != null ? Travel(rest, landing.Position) : 0;
        var depart = end - cadence - prepare;
        // 跨到另一侧划完后，空档足够时试从身体同侧下方回手，绕开另一只正在横划的手。
        var detour = false;
        if (tryDetour && !home && from.X * rest.X < 0 && gap >= 2 * cadence && landing != null)
        {
            var via = new ChartPoint(rest.X, 1);
            var distance = Math.Max(from.DistanceTo(via), via.DistanceTo(to));
            if (3 * distance * model.Geometry.JudgementRadiusMillimeters <= gap * model.MaxSpeedMillimetersPerSecond)
            {
                detour = true;
                target = rest = via;
                travel = prepare = gap / 2;
                depart = start + travel;
            }
        }
        Sample(start, travel);
        if (prepare > 0) Sample(depart, prepare);
        var air = times.Select(time =>
        {
            var p = prepare > 0 && time >= depart
                ? ChartPoint.Lerp(rest, landing!.Position, Smooth((time - depart) / prepare))
                : ChartPoint.Lerp(from, target, Smooth((time - start) / travel));
            return new HandFrame(time, p, []);
        }).ToArray();
        return new(track.Hand, i, next, start, end, air, detour);

        // 只在回放原有的 240 Hz 采样格上补帧。等待段由端点插值即可。
        void Sample(double begin, double duration)
        {
            const int hz = PlaybackSession.LogicHz;
            var first = (long)Math.Floor(begin * hz);
            var last = (long)Math.Ceiling((begin + duration) * hz);
            for (var k = first; k < last; k += 4) Add(k);
            Add(last);
            void Add(long tick)
            {
                var t = tick / (double)hz;
                if (t > start && (landing == null || t < end)) times.Add(t);
            }
        }

        static double Smooth(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
