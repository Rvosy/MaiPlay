using MaiPlay.Rendering;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>判定完成之后继续沿原轨道送手，按下一拍的准备时间安排抬手。</summary>
internal static class SlideFinish
{
    private const double Epsilon = 1e-8;
    private sealed record Extension(PlannedStroke Stroke, double Until, HandFrame[] Frames);

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var failed = plan.Errors.Select(e => e.Note.Id).ToHashSet();
        var extensions = new List<Extension>();
        foreach (var track in plan.Tracks)
        {
            var strokes = plan.Strokes.Where(s => s.Hand == track.Hand).ToArray();
            var index = 0;
            for (var i = 0; i < strokes.Length; i++)
            {
                var s = strokes[i];
                if (s.FullPath == null || failed.Contains(s.NoteId)) continue;
                token.ThrowIfCancellationRequested();
                while (index < track.Frames.Count && track.Frames[index].Time < s.Start) index++;
                var next = i + 1 < strokes.Length ? strokes[i + 1] : null;
                if (Extend(track.Frames, index, s, next, model) is { } extension) extensions.Add(extension);
            }
        }

        // 大多数尾段可一次通过。撞尾、抢判或两手相碰时按时间分开验证，保留不受影响的收尾。
        extensions.Sort((a, b) => a.Stroke.Start.CompareTo(b.Stroke.Start));
        if (extensions.Count == 0) return plan;
        return Apply(plan, extensions, model, token);
    }

    private static Extension? Extend(IReadOnlyList<HandFrame> frames, int first, PlannedStroke s,
        PlannedStroke? next, HumanMotionModel model)
    {
        var path = s.FullPath!;
        if (first + 1 >= frames.Count || frames[first].Time != s.Start || next?.SweepFromNoteId != null) return null;
        var last = first + 1;
        while (last < frames.Count && frames[last].Time < s.End) last++;
        if (last >= frames.Count || frames[last].Time != s.End || frames[last].Contacts.Count != 0 ||
            frames[last].Position.DistanceTo(path[^1].Position) < Epsilon) return null;
        var profile = frames[first].Contacts.Count == 1 ? ContactProfile.Palm : ContactProfile.Fingertips;
        // 搜索可能平移或等比伸缩了起滑时刻与速度。判定前的采样全部保留。
        var scale = (frames[first + 1].Time - s.Start) / (path[1].Time - path[0].Time);
        var full = ContactFrames(path, InputChannel.Touch, 0, profile);
        var tail = last - first;
        if (tail >= full.Length) return null;
        var naturalEnd = s.Start + (path[^1].Time - path[0].Time) * scale;
        var end = naturalEnd;
        var until = next?.Start ?? double.PositiveInfinity;
        var departure = end;
        if (next != null)
        {
            var j = last + 1;
            while (j < frames.Count && frames[j].Time < until)
                if (frames[j++].Contacts.Count > 0) return null;
            if (j >= frames.Count || frames[j].Time != until) return null;
            var distance = model.Geometry.DistanceMillimeters(path[^1].Position, frames[j].Position);
            if (next.Channel == InputChannel.Button)
            {
                // 按键要送到键面并从掌面换成指腹，和搜索时的换面预算一致。
                var face = CabinetGeometry.ButtonFace(frames[j].Position);
                distance = Math.Max(distance, model.Geometry.DistanceMillimeters(path[^1].Position, face)
                    + model.HandBodyRadiusMillimeters);
            }
            end = Math.Min(end, until - Math.Max(PlaybackSession.LogicStep, distance / model.MaxSpeedMillimetersPerSecond));
            departure = until - Math.Max(PlaybackSession.LogicStep, distance / model.PreferredSpeedMillimetersPerSecond);
        }
        if (end <= s.End + Epsilon) return null;
        var previous = frames[last - 1];
        var stretch = (end - previous.Time) / (naturalEnd - previous.Time);
        var follow = new List<HandFrame>();
        for (var i = tail; i < full.Length; i++)
        {
            var time = i == full.Length - 1 ? end :
                previous.Time + (path[i].Time - path[tail - 1].Time) * scale * stretch;
            var before = follow.Count == 0 ? previous : follow[^1];
            if (model.Geometry.DistanceMillimeters(before.Position, full[i].Position) >
                (time - before.Time) * model.MaxSpeedMillimetersPerSecond) return null;
            follow.Add(full[i] with { Time = time });
        }
        if (next == null || departure > end + Epsilon)
            follow.Add(follow[^1] with { Time = next == null ? end + .25 : departure });
        return new(s with { End = end, FullPath = null }, until, follow.ToArray());
    }

    private static HandPlan Apply(HandPlan plan, List<Extension> batch, HumanMotionModel model, CancellationToken token)
    {
        if (batch.Count == 0) return plan;
        token.ThrowIfCancellationRequested();
        var tracks = plan.Tracks.Select(t =>
        {
            var frames = new List<HandFrame>();
            var i = 0;
            foreach (var e in batch.Where(x => x.Stroke.Hand == t.Hand))
            {
                while (i < t.Frames.Count && t.Frames[i].Time < e.Stroke.Start) frames.Add(t.Frames[i++]);
                while (i < t.Frames.Count && t.Frames[i].Contacts.Count > 0) frames.Add(t.Frames[i++]);
                while (i < t.Frames.Count && t.Frames[i].Time < e.Until) i++;
                frames.AddRange(e.Frames);
            }
            frames.AddRange(t.Frames.Skip(i));
            return new HandTrack(t.Hand, frames);
        }).ToArray();
        if (TechniqueVerification.Replace(plan, tracks, batch.Select(e => e.Stroke).ToArray(), model, token) is { } result)
        {
            if (tracks.Length < 2) return result;
            // 离屏时另一只手可以退让，单看接触圆无法判断前臂相交。用实际播放器的
            // 手腕、前臂和手指近似体，比较送手到下一次落手期间的占用时间。
            var original = new PlayerMotion(plan.Replay);
            var proposed = new PlayerMotion(result.Replay);
            var finish = tracks.Max(t => t.Frames[^1].Time);
            var safe = batch.Where(e =>
            {
                var delta = 0;
                var start = (int)Math.Floor(e.Stroke.Start * PlaybackSession.LogicHz);
                var stop = Math.Min(finish, e.Until) * PlaybackSession.LogicHz;
                for (var i = start; i < stop; i++)
                {
                    var time = i * PlaybackSession.LogicStep;
                    if (PlayerMotion.Overlap(proposed.At(time))) delta++;
                    if (PlayerMotion.Overlap(original.At(time))) delta--;
                }
                return delta <= 0;
            }).ToList();
            return safe.Count == batch.Count ? result : Apply(plan, safe, model, token);
        }
        if (batch.Count == 1) return plan;
        var mid = batch.Count / 2;
        return Apply(Apply(plan, batch[..mid], model, token), batch[mid..], model, token);
    }
}
