using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 姿态、机台键程和外键声共用这段时间映射。空打不进入判定器。
internal sealed record OpeningPractice(PlayerMotion Motion, double From, double Until, double End)
{
    private const double Transition = 2 * HumanMotionModel.DefaultPreferredStrikeIntervalSeconds;
    internal double Start => End - (Until - From) - 2 * Transition;
    internal double Offset => Start + Transition - From;
    private readonly record struct Stroke(double Start, double End, double Effort, int Buttons);
    private readonly record struct Hit(double Time, HandSide? Sweep);

    internal static OpeningPractice? Select(Chart chart, HandReplay replay, double tapSpeed, double touchSpeed,
        double duration = 4)
    {
        var available = duration - 2 * Transition;
        if (chart.Notes.Count == 0 || replay.Hands.Count == 0) return null;
        var end = chart.Notes.Min(n => NoteMotion.AppearTime(n, tapSpeed, touchSpeed));
        var tracks = replay.Hands.Select(hand => replay.TrackFor(hand)!).ToArray();
        end = Math.Min(end, tracks.Min(t => t.Frames[0].Time) - PlayerMotion.ApproachTime);

        // 双手占用重叠的动作一起取舍，避免从长按或划星中途起手、收手。
        var hits = new List<Hit>();
        var strokes = new List<Stroke>();
        foreach (var track in tracks) Collect(track, strokes, hits);
        hits.Sort((a, b) => a.Time.CompareTo(b.Time));
        var groups = new List<Stroke>();
        foreach (var stroke in strokes.OrderBy(s => s.Start))
        {
            if (groups.Count == 0 || groups[^1].End < stroke.Start) groups.Add(stroke);
            else
            {
                var last = groups[^1];
                groups[^1] = new(last.Start, Math.Max(last.End, stroke.End), last.Effort + stroke.Effort,
                    last.Buttons + stroke.Buttons);
            }
        }

        // 优先保留接近目标时长、有外键的片段。短谱取能完整打完的部分。
        var first = 0;
        int firstHit = 0, afterHit = 0;
        double effort = 0;
        int buttons = 0;
        Stroke best = default;
        (bool Full, bool HasButtons, double Effort) Rank(Stroke s) =>
            (s.End - s.Start >= available - 2 * Transition, s.Buttons > 0, s.Effort);
        for (var i = 0; i < groups.Count; i++)
        {
            var current = groups[i];
            effort += current.Effort;
            buttons += current.Buttons;
            while (first <= i && current.End - groups[first].Start > available)
            {
                buttons -= groups[first].Buttons;
                effort -= groups[first++].Effort;
            }
            if (first > i) continue;
            // 若下一组仍能完整放入，扩展窗口不会降低密度分或峰值。
            var start = groups[first].Start;
            if (i + 1 < groups.Count && groups[i + 1].End - start <= available) continue;
            while (hits[firstHit].Time < start) firstHit++;
            while (afterHit < hits.Count && hits[afterHit].Time <= current.End) afterHit++;
            var candidate = new Stroke(start, current.End, effort + Burst(hits, firstHit, afterHit), buttons);
            if (Rank(candidate).CompareTo(Rank(best)) > 0) best = candidate;
        }
        return best.Effort > 0 ? new(PlayerMotion.ForReplay(replay), best.Start, best.End, end) : null;
    }

    // 两个舒适拍键间隔内，双手常规交替可各落两次。只奖励整段中最密的一次爆发，
    // 两手在同一短窗内配对的扫键续击各加一份，单手长扫不能代替另一手。
    private static int Burst(List<Hit> hits, int first, int end)
    {
        const double window = 2 * HumanMotionModel.DefaultPreferredStrikeIntervalSeconds;
        int peak = 0, left = 0, right = 0;
        for (var i = first; i < end; i++)
        {
            if (hits[i].Sweep == HandSide.Left) left++;
            if (hits[i].Sweep == HandSide.Right) right++;
            while (hits[i].Time - hits[first].Time >= window)
            {
                if (hits[first].Sweep == HandSide.Left) left--;
                if (hits[first].Sweep == HandSide.Right) right--;
                first++;
            }
            peak = Math.Max(peak, i - first + 1 + 2 * Math.Min(left, right));
        }
        return Math.Max(0, peak - 4);
    }

    private static void Collect(HandTrack track, List<Stroke> strokes, List<Hit> hits)
    {
        var frames = track.Frames;
        for (var i = 0; i < frames.Count; i++)
        {
            if (frames[i].Contacts.Count == 0) continue;
            var start = frames[i].Time;
            hits.Add(new(start, null));
            var button = false;
            int continuations = 0;
            double distance = 0;
            while (frames[i].Contacts.Count > 0)
            {
                var down = !frames[i].ButtonGlide && frames[i].Contacts.Any(c => c.Channel == InputChannel.Button);
                if (down && frames[i].Time > start && frames[i - 1].ButtonGlide)
                {
                    hits.Add(new(frames[i].Time, track.Hand));
                    continuations++;
                }
                button |= down;
                distance += frames[i].Position.DistanceTo(frames[i + 1].Position);
                i++;
            }
            // 行程已计入扫动本身，贴着键缝滑入下一键再计半次落手。
            strokes.Add(new(start, frames[i].Time, 1 + distance + .5 * continuations, button ? 1 : 0));
        }
    }

    internal PlayerPose At(double time)
    {
        if (time <= Start || time >= End) return Motion.At(time);
        if (time >= From + Offset && time <= Until + Offset) return Motion.At(time - Offset);
        var live = Motion.At(time);
        var source = Motion.At(time < From + Offset ? From : Until);
        var t = (float)(Math.Min(time - Start, End - time) / Transition);
        return PlayerModel.Reach(live, source, t);
    }
}
