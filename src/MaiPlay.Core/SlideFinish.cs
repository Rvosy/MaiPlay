using MaiPlay.Rendering;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>按实际换位行程安排起滑，判定后沿原轨道送手到尾端。</summary>
internal static class SlideFinish
{
    private const double Epsilon = 1e-8;
    private sealed record Change(PlannedStroke Stroke, double From, double Until, HandFrame[] Frames)
    {
        public PlannedStroke? Lead { get; init; }
        public double? Departure { get; init; }
    }

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var failed = plan.Errors.Select(e => e.Note.Id).ToHashSet();
        var extensions = new List<Change>();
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
        return Apply(plan, extensions.Select(e => new[] { e }).ToList(), model, token);
    }

    // 分工与补尾已确定后，逐条收掉普通滑轨入口处多余的等待，同拍双星必须一起验证。
    internal static HandPlan AlignStarts(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var notes = plan.Chart.Notes;
        var linked = plan.Diagnostics!.SlideConnections.SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        foreach (var c in plan.Diagnostics.CoveredDemands) linked.UnionWith(c.ActionDemandIds);
        var slides = notes.Where(n => n.Kind == NoteKind.Slide).GroupBy(n => Math.Round(n.SlideStartTime, 7));
        var actions = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToLookup(s => s.NoteId);
        var changes = new Dictionary<PlannedStroke, Change>();
        foreach (var track in plan.Tracks)
        {
            var frames = track.Frames;
            var strokes = plan.Strokes.Where(s => s.Hand == track.Hand).ToArray();
            var first = 0;
            for (var i = 1; i < strokes.Length; i++)
            {
                var s = strokes[i];
                if (s is not { Technique: HandTechnique.Slide, Method: "free" or "paired-slide" } ||
                    linked.Contains(s.NoteId)) continue;
                var note = notes[s.NoteId];
                if (s.Start - note.SlideStartTime < PlaybackSession.LogicStep ||
                    !note.SlidePath!.IsWifi && actions[s.NoteId].Count() != 1) continue;
                var previous = strokes[i - 1];
                while (first < frames.Count && frames[first].Time < previous.End) first++;
                if (first >= frames.Count || frames[first].Time != previous.End || frames[first].Contacts.Count != 0) continue;
                var hit = first + 1;
                while (hit < frames.Count && frames[hit].Contacts.Count == 0 && frames[hit].Position == frames[first].Position) hit++;
                if (hit >= frames.Count || frames[hit].Time != s.Start) continue;
                var last = hit + 1;
                while (last < frames.Count && frames[last].Contacts.Count != 0) last++;
                if (last >= frames.Count || frames[last].Time != s.End) continue;
                var from = frames[first].Position;
                var to = frames[hit].Position;
                var travel = previous.Channel == InputChannel.Button ? model.ButtonTransferTime(from, to)
                    : 1.5 * model.Geometry.DistanceMillimeters(from, to) / model.MaxSpeedMillimetersPerSecond;
                var flight = Math.Max(PlaybackSession.LogicStep, travel);
                var release = previous.End;
                var down = previous.Start;
                if (previous is { Technique: HandTechnique.Strike, Channel: InputChannel.Button, SweepFromNoteId: null } &&
                    notes[previous.NoteId] is { Kind: NoteKind.Tap } tap && tap.StartPosition == note.StartPosition &&
                    Math.Abs(tap.Time - note.SlideStartTime) < Epsilon && first > 0 && frames[first - 1].Time == previous.Start &&
                    !linked.Contains(previous.NoteId))
                {
                    // 同位复打只需一次明确边沿。上一拍已松开时，尽量在正拍击键，随后立即换面。
                    if (first == 1 || frames[first - 2].Time < tap.Time - PlaybackSession.LogicStep)
                        down = Math.Min(previous.Start, tap.Time);
                    release = Math.Min(release, down + Pulse / 2);
                }
                var start = Math.Max(note.SlideStartTime, release + flight);
                if (s.Start - start < PlaybackSession.LogicStep) continue;
                var shorter = release < previous.End;
                var lead = shorter ? previous with { Start = down, End = release } : null;
                var until = last + 1 < frames.Count ? frames[last + 1].Time : double.PositiveInfinity;
                var path = frames.Skip(hit).Take(last - hit + 1);
                changes.Add(s, new(s with { Start = start, FullPath = null }, frames[shorter ? first - 1 : first + 1].Time,
                    until, shorter ? [frames[first - 1] with { Time = down }, frames[first] with { Time = release }, .. path] : [.. path])
                {
                    Lead = lead, Departure = release
                });
            }
        }
        var batches = new List<Change[]>();
        foreach (var group in slides.OrderBy(g => g.Key))
        {
            // 一颗 Wi-Fi 有两只手的接触。按动作分组，任一手没空都保留原来的同步时刻。
            var row = group.SelectMany(n => actions[n.Id]).ToArray();
            if (row.Length is < 1 or > 2 || row.Length == 2 && row[0].Hand == row[1].Hand ||
                group.Any(n => !actions[n.Id].Any()) || row.Any(s => !changes.ContainsKey(s))) continue;
            var ready = row.Max(s => changes[s].Stroke.Start);
            if (row.Any(s => s.Start - ready < PlaybackSession.LogicStep)) continue;
            batches.Add(row.Select(s =>
            {
                var entry = changes[s];
                // 入口提前，短轨尽量放慢到原谱时长。预判后收手的轨道不向后侵占下一拍。
                var end = Math.Clamp(notes[s.NoteId].EndTime, ready + (s.End - s.Start), s.End);
                var scale = (end - ready) / (s.End - s.Start);
                var frames = entry.Frames.Select(f => f.Time < s.Start ? f : f with
                {
                    Time = f.Time == s.End ? end : ready + (f.Time - s.Start) * scale
                }).ToArray();
                return entry with { Stroke = entry.Stroke with { Start = ready, End = end }, Frames = frames };
            }).ToArray());
        }
        var aligned = Apply(plan, batches, model, token);
        return FinishStrikes(aligned, model, token);
    }

    // 分手确定后再安排扫尾和换面。只有末拍仍停在入口时才补弧，不覆盖已有的收势。
    private static HandPlan FinishStrikes(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var changes = new List<Change[]>();
        foreach (var track in plan.Tracks)
        {
            var frames = track.Frames;
            var i = 1;
            var actions = plan.Strokes.Where(s => s.Hand == track.Hand).ToArray();
            for (var k = 0; k < actions.Length; k++)
            {
                var strike = actions[k];
                var next = k + 1 < actions.Length ? actions[k + 1] : null;
                if (strike.Channel != InputChannel.Button && strike.SweepFromNoteId == null ||
                    next?.SweepFromNoteId != null ||
                    plan.Diagnostics!.CoveredDemands.Any(c => c.ActionDemandIds.Contains(strike.NoteId))) continue;
                while (i < frames.Count && frames[i].Time < strike.End) i++;
                if (i >= frames.Count || frames[i].Time != strike.End || frames[i].Contacts.Count > 0 ||
                    frames[i - 1].Time != strike.Start || frames[i - 1].Position != frames[i].Position) continue;
                var j = i + 1;
                while (j < frames.Count && frames[j].Contacts.Count == 0 && frames[j].Position == frames[i].Position) j++;
                if (next == null ? j != frames.Count :
                    j >= frames.Count || frames[j].Time != next.Start || frames[j].Contacts.Count == 0) continue;
                if (strike.SweepFromNoteId != null && i >= 2 &&
                    plan.Chart.Notes[strike.NoteId] is { Kind: NoteKind.Tap } key &&
                    SweepExit(strike, key, frames[i - 2], frames[i - 1], next == null ? null : frames[j], model) is { } exit)
                {
                    changes.Add([exit]);
                    continue;
                }
                if (strike.Channel != InputChannel.Button || strike.Technique != HandTechnique.Strike ||
                    next is not { Channel: InputChannel.Touch, Technique: HandTechnique.Slide }) continue;
                var release = next.Start - model.ButtonTransferTime(frames[i].Position, frames[j].Position);
                release = Math.Max(release, strike.Start + Pulse / 2);
                var note = plan.Chart.Notes[strike.NoteId];
                // 短长按也须真正守住。只借用尾部至多一次点按的时间，保留完整的头判。
                if (note.Kind == NoteKind.Hold)
                    release = Math.Max(release, note.EndTime - Math.Min(Pulse, note.Duration * .15));
                if (release >= strike.End - Epsilon) continue;
                changes.Add([new(strike with { End = release }, strike.End, next.Start,
                    [frames[i] with { Time = release }]) { Departure = release }]);
            }
        }
        return Apply(plan, changes, model, token);
    }

    // 扫到最后一键的入口时仍有角速度。键帽上收至键心，内屏则让余速带入离屏回程。
    private static Change? SweepExit(PlannedStroke stroke, ChartNote key, HandFrame previous, HandFrame edge,
        HandFrame? next, HumanMotionModel model)
    {
        if (previous.Contacts.Count == 0 || next != null && next.Time <= stroke.End) return null;
        var a = Math.Atan2(previous.Position.Y, previous.Position.X);
        var b = Math.Atan2(edge.Position.Y, edge.Position.X);
        var speed = Math.IEEERemainder(b - a, 2 * Math.PI) / (edge.Time - previous.Time);
        var center = SlidePath.ButtonPosition(key.StartPosition);
        var remaining = Math.IEEERemainder(Math.Atan2(center.Y, center.X) - b, 2 * Math.PI);
        if (remaining * speed <= 0 || Math.Abs(remaining) > Math.PI / 4) return null;
        if (stroke.Channel == InputChannel.Touch)
            return ScreenSweepExit(stroke, edge, next, b, speed, remaining, model);
        if (next == null) return null;
        var end = stroke.End;
        if (next.Contacts[0].Channel == InputChannel.Touch)
            end = Math.Min(end, Math.Max(stroke.Start + Pulse / 2,
                next.Time - model.ButtonTransferTime(edge.Position, next.Position)));
        if (end <= stroke.Start) return null;
        var duration = end - stroke.Start;
        // 角速度按 1-u² 衰减。若已接近键心，提前收住，避免指尖抢到下一键。
        var arc = Math.CopySign(Math.Min(Math.Abs(remaining), 2 * Math.Abs(speed) * duration / 3), remaining);
        var count = (int)Math.Ceiling(duration * PlaybackSession.LogicHz);
        var points = new ContactPoint[count + 1];
        for (var k = 0; k <= count; k++)
        {
            var u = (double)k / count;
            var angle = b + arc * u * (1.5 - .5 * u * u);
            points[k] = new(k == count ? end : stroke.Start + u * duration,
                k == 0 ? edge.Position : SlidePath.Polar(angle, CabinetGeometry.ButtonRadius));
        }
        var frames = ContactFrames(points, InputChannel.Button, 0, ContactProfile.Fingertips);
        if (model.Geometry.DistanceMillimeters(frames[^1].Position, next.Position) >
            (next.Time - end) * model.MaxSpeedMillimetersPerSecond) return null;
        return new(stroke with { End = end }, stroke.Start, next.Time, frames);
    }

    private static Change? ScreenSweepExit(PlannedStroke stroke, HandFrame edge, HandFrame? next,
        double angle, double speed, double remaining, HumanMotionModel model)
    {
        if (edge.Contacts is not [{ RigidGroup: "fingers" }, _, _, _]) return null;
        var radius = edge.Position.DistanceTo(default);
        var radiusMm = radius * model.Geometry.JudgementRadiusMillimeters;
        // 顺势多送一个逻辑帧的路程，最多半个手部半径。保持原扫动半径，避免擦到相邻区。
        var extra = Math.Min(Math.Abs(speed) * PlaybackSession.LogicStep, model.HandBodyRadiusMillimeters / (2 * radiusMm));
        // 角速度按 1 - 0.6u² 衰减，平均为入区的 80%。松手后由 HandPreparation 继续沿切线滑出。
        var duration = (Math.Abs(remaining) + extra) / (.8 * Math.Abs(speed));
        var until = next?.Time ?? double.PositiveInfinity;
        if (next != null)
        {
            // 为回程的加减速留出时间。赶拍时少送一段，不移动下一拍。
            var target = SlidePath.Polar(angle + .8 * speed * duration, radius);
            var travel = model.Geometry.DistanceMillimeters(target, next.Position) / model.MaxSpeedMillimetersPerSecond;
            duration = Math.Min(duration, until - stroke.Start - Math.Max(PlaybackSession.LogicStep, 1.5 * travel));
        }
        if (duration < PlaybackSession.LogicStep) return null;
        var end = stroke.Start + duration;
        var count = (int)Math.Ceiling(duration * PlaybackSession.LogicHz);
        var frames = new HandFrame[count + 1];
        frames[0] = edge;
        for (var k = 1; k <= count; k++)
        {
            var u = (double)k / count;
            var p = SlidePath.Polar(angle + speed * duration * u * (1 - .2 * u * u), radius);
            frames[k] = k == count ? new(end, p, []) :
                new(stroke.Start + duration * u, p, Fingers(p, InputChannel.Touch));
        }
        return new(stroke with { End = end }, stroke.Start, until, frames);
    }

    private static Change? Extend(IReadOnlyList<HandFrame> frames, int first, PlannedStroke s,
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
        return new(s with { End = end, FullPath = null }, s.End, until, follow.ToArray());
    }

    private static HandPlan Apply(HandPlan plan, List<Change[]> batch, HumanMotionModel model, CancellationToken token)
    {
        if (batch.Count == 0) return plan;
        token.ThrowIfCancellationRequested();
        var changes = batch.SelectMany(g => g).OrderBy(c => c.From).ToArray();
        var tracks = plan.Tracks.Select(t =>
        {
            var frames = new List<HandFrame>();
            var i = 0;
            foreach (var e in changes.Where(x => x.Stroke.Hand == t.Hand))
            {
                while (i < t.Frames.Count && t.Frames[i].Time < e.From) frames.Add(t.Frames[i++]);
                while (i < t.Frames.Count && t.Frames[i].Time < e.Until) i++;
                frames.AddRange(e.Frames);
            }
            frames.AddRange(t.Frames.Skip(i));
            return new HandTrack(t.Hand, frames);
        }).ToArray();
        if (TechniqueVerification.Replace(plan, tracks, changes.SelectMany(e => e.Lead is { } lead ? new[] { lead, e.Stroke } : [e.Stroke]).ToArray(), model, token) is { } result)
        {
            if (tracks.Length < 2) return result;
            // 离屏时另一只手可以退让，单看接触圆无法判断前臂相交。用实际播放器的
            // 手腕、前臂和手指近似体，比较送手到下一次落手期间的占用时间。
            var original = PlayerMotion.ForReplay(plan.Replay);
            var proposed = PlayerMotion.ForReplay(result.Replay);
            var finish = tracks.Max(t => t.Frames[^1].Time);
            var safe = batch.Where(entries => entries.All(e =>
            {
                var delta = 0;
                var start = (long)Math.Floor((e.Departure ?? e.Stroke.Start) * PlaybackSession.LogicHz);
                var stop = Math.Min(finish, e.Until) * PlaybackSession.LogicHz;
                for (var i = start; i < stop; i++)
                {
                    var time = i * PlaybackSession.LogicStep;
                    if (PlayerMotion.Overlap(proposed.At(time))) delta++;
                    if (PlayerMotion.Overlap(original.At(time))) delta--;
                }
                return delta <= 0;
            })).ToList();
            return safe.Count == batch.Count ? result : Apply(plan, safe, model, token);
        }
        if (batch.Count == 1) return plan;
        var mid = batch.Count / 2;
        return Apply(Apply(plan, batch[..mid], model, token), batch[mid..], model, token);
    }
}
