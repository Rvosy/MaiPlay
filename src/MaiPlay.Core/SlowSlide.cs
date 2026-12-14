using MaiPlay.Rendering;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>按可腾出的时间、实际消区和中间要接的音，比较连续划、延后整划与预划补尾。</summary>
internal static class SlowSlide
{
    private const double Step = PlaybackSession.LogicStep;
    private sealed record Split(HandFrame[] Prefix, HandFrame[] Tail)
    {
        public double Free => Prefix[^1].Time;
        public double Resume => Tail[0].Time;
        public HandFrame[] Whole() => [.. Prefix[..^1].Select(f => f with { Time = f.Time + (Resume - Free) }), .. Tail];

        public bool WaitsForTail(int id, IReadOnlyList<SlideTrace> trace, double? sharedEnd = null)
        {
            var events = trace.Where(t => t.NoteId == id && t.Branch == 0).ToArray();
            return events.LastOrDefault(t => t.Time <= (sharedEnd ?? Free) + 2 * Step)?.RemainingAreas is 1 or 2 &&
                events.FirstOrDefault(t => t.RemainingAreas == 0) is { } done &&
                done.Time >= Resume && done.Time <= Tail[^1].Time + Step;
        }
    }

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var linked = plan.Diagnostics!.SlideConnections.SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        foreach (var c in plan.Diagnostics.CoveredDemands)
        {
            linked.Add(c.DemandId);
            if (plan.Chart.Notes[c.DemandId].Kind == NoteKind.Slide) linked.UnionWith(c.ActionDemandIds);
        }
        var slides = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var radiusTime = model.Geometry.JudgementRadiusMillimeters / model.PreferredSpeedMillimetersPerSecond;
        // 往返两个直径、平滑起停（峰速为均速的 1.5 倍），另留一次击打。
        var slack = 6 * radiusTime + model.PreferredStrikeIntervalSeconds;
        bool Eligible(ChartNote n) => !linked.Contains(n.Id) && !n.IsHeadless &&
            n.SlidePath is { IsWifi: false, Segments.Count: 1 } p &&
            n.Duration >= p.Length * radiusTime + slack && n.Duration >= 2 * p.Length * radiusTime;

        // 两条轨道只在头尾短暂碰面时由实际回放检查干涉。共用大段时间的轨道必须整体决策。
        ChartNote[] Together(ChartNote n) => slides.Where(m =>
            Math.Min(n.EndTime, m.EndTime) - Math.Max(n.SlideStartTime, m.SlideStartTime) >= slack ||
            m.StartPosition == n.StartPosition && Math.Abs(m.Time - n.Time) < 1e-7).ToArray();
        foreach (var note in slides.Where(Eligible))
        {
            token.ThrowIfCancellationRequested();
            var group = Together(note);
            if (group.Length == 2 && group[0] == note && Eligible(group[1]) && Together(group[1]).Length == 2)
                plan = Pair(plan, note, group[1], model, radiusTime, slack, token) ?? plan;
            if (group.Length != 1) continue;
            var old = plan.Strokes.Where(s => s.NoteId == note.Id).ToArray();
            if (old.Length > 1 || old.FirstOrDefault()?.Method is "inward-release" or "inward-return" or "shared-path") continue;
            var start = old.FirstOrDefault()?.Start ?? note.SlideStartTime;
            var travel = note.SlidePath!.Length * radiusTime;
            var original = new PlayerMotion(plan.Replay);
            // 已有轨道为绕开长按而缩进时，预划仍要沿用该半径。
            var scale = old.Length == 0 ? 1 : plan.Replay.PoseAt(old[0].Hand, start)!.Position.DistanceTo(default);
            if (Math.Abs(scale - 1) < 1e-7) scale = 1;
            foreach (var route in Routes(plan.Chart, note, start, travel, slack, scale))
            {
                var split = route;
                if (old.Length == 1)
                {
                    // 另一手的 Touch 若会提前碰末区，等它离开再推进队列。不能把尾判交给中途的夹音。
                    var area = "A" + note.EndPosition;
                    var lift = plan.Replay.Events.LastOrDefault(e => e.Time >= start && e.Time < route.Resume &&
                        !e.IsDown && e.Channel == InputChannel.Touch && e.Area == area &&
                        plan.Replay.HandForSource(e.Source) != old[0].Hand);
                    if (lift != null && route.Resume - lift.Time - travel >= slack)
                    {
                        var delay = lift.Time + 2 * Step - start;
                        split = route with { Prefix = route.Prefix.Select(f => f with { Time = f.Time + delay }).ToArray() };
                    }
                }
                var middle = plan.Chart.Notes.Any(n => n.Kind != NoteKind.Slide && n.Time >= split.Free && n.Time < split.Resume);
                // 没有夹音且腾出的时间连回正、再做一次自然划动都不够，维持原本的连续手势。
                if (!middle && split.Resume - split.Free < slack + travel) continue;
                var candidate = Schedule(plan, note, old, split, original, model, token);
                if (candidate == null) continue;
                plan = candidate;
                break;
            }
        }
        return plan;
    }

    // 先让短轨走完，再清慢轨的前段。两条轨须一起重判，提前单独评估预划会漏掉这个解。
    private static HandPlan? DeferPrefix(HandPlan plan, Dictionary<HandSide, HandTrack> tracks,
        List<PlannedStroke> keep, PlannedStroke prefix, PlannedStroke tail, Split split,
        HumanMotionModel model, CancellationToken token)
    {
        foreach (var gap in plan.Gaps)
        {
            var note = plan.Chart.Notes[gap.NoteId];
            if (note.SlidePath is not { IsWifi: false, Segments.Count: 1 } || note.IsHeadless ||
                note.SlideStartTime >= prefix.End || note.EndTime <= prefix.Start || note.EndTime >= tail.Start ||
                plan.Diagnostics!.SlideConnections.Any(c => c.PreviousId == note.Id || c.NextId == note.Id)) continue;
            var motion = CreateMotions(plan.Chart with { Notes = [note] }, token).Single();
            var path = ContactFrames(motion.FullPath ?? motion.Points, InputChannel.Touch, 0);
            var shift = path[^1].Time + model.PreferredStrikeIntervalSeconds - prefix.Start;
            if (shift <= 0 || prefix.End + shift >= tail.Start) continue;
            var delayed = split.Prefix.Select(f => f with { Time = f.Time + shift }).ToArray();
            var other = Other(prefix.Hand);
            var booked = keep.Append(tail);
            var first = Insert(tracks.GetValueOrDefault(other), other, booked, [], path, model);
            if (first == null) continue;
            var second = Insert(tracks[prefix.Hand], prefix.Hand, booked, [prefix], delayed, model);
            if (second == null) continue;
            var added = new PlannedStroke[]
            {
                new(note.Id, other, path[0].Time, path[^1].Time, InputChannel.Touch, HandTechnique.Slide)
                    { Method = "slide-gap" },
                prefix with { Start = delayed[0].Time, End = delayed[^1].Time },
                tail
            };
            var adjusted = split with { Prefix = delayed };
            if (TechniqueVerification.Replace(plan, new[] { first, second }.OrderBy(t => t.Hand).ToArray(),
                added, model, token, acceptTrace: trace => adjusted.WaitsForTail(prefix.NoteId, trace)) is { } result)
                return result;
        }
        return null;
    }

    // 两条慢轨可以错开出发。仅在尾判同拍、各有独立划手、前段之后有共同空档时成对尝试。
    private static HandPlan? Pair(HandPlan plan, ChartNote a, ChartNote b, HumanMotionModel model,
        double radiusTime, double slack, CancellationToken token)
    {
        var old = plan.Strokes.Where(s => s.NoteId == a.Id || s.NoteId == b.Id).OrderBy(s => s.NoteId).ToArray();
        if (old.Length != 2 || old[0].Hand == old[1].Hand || old[0].NoteId == old[1].NoteId ||
            old.Any(s => s.Method is "shared-path" or "inward-release" or "inward-return") ||
            Math.Abs(a.EndTime - b.EndTime) > model.PreferredStrikeIntervalSeconds) return null;
        var start = old.Max(s => s.Start);
        var end = Math.Min(a.EndTime, b.EndTime);
        if (plan.Chart.Notes.Any(n => n.Kind != NoteKind.Slide && n.Time > start && n.Time < end - Step)) return null;

        var splits = old.Select(s =>
        {
            var n = plan.Chart.Notes[s.NoteId];
            return Routes(plan.Chart, n, start, n.SlidePath!.Length * radiusTime, slack).FirstOrDefault();
        }).OfType<Split>().ToArray();
        if (splits.Length != 2 || Math.Abs(splits[0].Resume - splits[1].Resume) > model.PreferredStrikeIntervalSeconds)
            return null;
        // 把动作放在共同空档中间，两边都能收手，避开先到那条轨在入口处的其他接触。
        var available = splits.Min(s => s.Resume) - splits.Max(s => s.Free);
        if (available < slack) return null;
        if (SharedCenter(plan, old, splits, radiusTime, model, token) is { } center) return center;
        if (SharedCircle(plan, old, splits, slack, model, token) is { } shared) return shared;
        var delay = Math.Floor(available / 2 / Step) * Step;
        var tracks = new List<HandTrack>();
        var strokes = new List<PlannedStroke>();
        for (var i = 0; i < old.Length; i++)
        {
            var s = old[i];
            var prefix = splits[i].Prefix.Select(f => f with { Time = f.Time + delay }).ToArray();
            splits[i] = new(prefix, splits[i].Tail);
            var split = splits[i];
            var keep = plan.Strokes.Where(p => p != s && p.Hand == s.Hand);
            var track = FanSweep.Join(plan.Replay.TrackFor(s.Hand), keep, [s], [.. prefix, .. split.Tail], model);
            if (track == null) return null;
            tracks.Add(track);
            strokes.Add(s with { Start = prefix[0].Time, End = split.Free, FullPath = null, Method = "slide-prepare" });
            strokes.Add(s with { Start = split.Resume, End = split.Tail[^1].Time, FullPath = null, Method = "slide-resume" });
        }
        return Verify(plan, tracks, strokes, old.Min(s => s.Start), Math.Max(a.EndTime, b.EndTime),
            new PlayerMotion(plan.Replay), model, token,
            trace => splits[0].WaitsForTail(old[0].NoteId, trace) && splits[1].WaitsForTail(old[1].NoteId, trace));
    }

    // 对向 v 或异侧镜像 S/Z。横掌沿两轨的中线扫过 B、C，离屏后各用本侧手补尾。
    private static HandPlan? SharedCenter(HandPlan plan, PlannedStroke[] old, Split[] splits, double radiusTime,
        HumanMotionModel model, CancellationToken token)
    {
        var a = plan.Chart.Notes[old[0].NoteId];
        var b = plan.Chart.Notes[old[1].NoteId];
        var p = a.SlidePath!;
        var q = b.SlidePath!;
        var shapes = (p.Segments[0].Shape, q.Segments[0].Shape);
        if (shapes == ("v", "v"))
        {
            if (a.StartPosition != b.EndPosition || b.StartPosition != a.EndPosition) return null;
        }
        else if (shapes is not (("s", "z") or ("z", "s")) || a.StartPosition == b.StartPosition) return null;
        var first = Side(splits[0].Tail[^1].Position);
        if (first == Side(splits[1].Tail[^1].Position)) return null;

        // 取进心段两侧的中点确定推掌方向。用既有横掌和 B 圈半径，不扩张触区。
        var middle = ChartPoint.Lerp(p.PointAtDistance(1d / 3), q.PointAtDistance(1d / 3), .5);
        var length = middle.DistanceTo(default);
        if (length < 1e-7) return null;
        var radius = SlidePath.TouchPosition("B1").DistanceTo(default);
        var axis = new ChartPoint(-middle.Y / length, middle.X / length);
        var from = ChartPoint.Lerp(default, middle, radius / length);
        var to = new ChartPoint(-from.X, -from.Y);
        var start = Math.Max(a.SlideStartTime, b.SlideStartTime) + radiusTime;
        var end = start + 2 * radius * radiusTime;
        if (splits.Min(s => s.Resume) - end < model.PreferredStrikeIntervalSeconds) return null;
        var palm = ContactFrames([new(start, from, axis), new(end, to, axis)], InputChannel.Touch, 0);
        var ids = new HashSet<int> { a.Id, b.Id };
        var original = new PlayerMotion(plan.Replay);
        var index = Side(from) == first ? 0 : 1;
        foreach (var i in new[] { index, 1 - index })
        {
            var hand = i == 0 ? first : Other(first);
            var tracks = TechniqueVerification.Join(plan, ids, h => h == hand
                ? [.. palm, .. splits[i].Tail] : splits[1 - i].Tail, model);
            if (tracks == null) continue;
            var strokes = new List<PlannedStroke>
            {
                new(old[i].NoteId, hand, start, end, InputChannel.Touch, HandTechnique.Slide) { Method = "shared-center" }
            };
            for (var k = 0; k < 2; k++)
                strokes.Add(old[k] with { Hand = k == 0 ? first : Other(first), Start = splits[k].Resume,
                    End = splits[k].Tail[^1].Time, FullPath = null, Method = "slide-resume" });
            var candidate = Verify(plan, tracks, strokes, old.Min(s => s.Start), Math.Max(a.EndTime, b.EndTime),
                original, model, token, trace =>
                    splits[0].WaitsForTail(a.Id, trace, end) && splits[1].WaitsForTail(b.Id, trace, end));
            if (candidate != null) return candidate;
        }
        return null;
    }

    // 同向的两条对径 p/q 共用内圈。两手各清入口，一手沿圈继续带过另一条的后半圈。
    private static HandPlan? SharedCircle(HandPlan plan, PlannedStroke[] old, Split[] splits, double slack,
        HumanMotionModel model, CancellationToken token)
    {
        var a = plan.Chart.Notes[old[0].NoteId];
        var b = plan.Chart.Notes[old[1].NoteId];
        var shape = a.SlidePath!.Segments[0].Shape;
        if (shape is not ("p" or "q") || b.SlidePath!.Segments[0].Shape != shape ||
            Math.Abs(a.StartPosition - b.StartPosition) != 4 || Math.Abs(a.EndPosition - b.EndPosition) != 4 ||
            splits.Any(s => Side(s.Prefix[0].Position) != Side(s.Tail[^1].Position))) return null;

        var lead = splits[0].Prefix;
        var other = splits[1].Prefix;
        // 找两段弧的接缝，拼出的连续轨迹仍须通过实际速度和消区检查。
        var join = Enumerable.Range(1, other.Length - 2).MinBy(i => lead[^1].Position.DistanceTo(other[i].Position));
        var cut = Array.FindIndex(other, f => f.Position.DistanceTo(default) <= .5);
        if (cut <= 0 || cut >= join) return null;
        HandFrame[] circle = [.. lead[..^1], .. other[join..]];
        var helper = other[..(cut + 1)];
        helper[^1] = helper[^1] with { Contacts = [] };
        var start = lead[0].Time;
        var wait = splits.Min(s => s.Resume) - start - (circle.Length - 1) * Step;
        if (wait < slack) return null;
        var delay = Math.Floor(wait / 2 / Step) * Step;
        var strokes = new List<PlannedStroke>();
        var ids = new HashSet<int> { a.Id, b.Id };
        IReadOnlyList<HandFrame> Frames(HandSide hand)
        {
            var i = Side(lead[0].Position) == hand ? 0 : 1;
            var prefix = (i == 0 ? circle : helper).Select((f, j) => f with { Time = start + delay + j * Step }).ToArray();
            var split = splits[i];
            strokes.Add(old[i] with { Hand = hand, Start = prefix[0].Time, End = prefix[^1].Time,
                FullPath = null, Method = "slide-prepare" });
            strokes.Add(old[i] with { Hand = hand, Start = split.Resume, End = split.Tail[^1].Time,
                FullPath = null, Method = "slide-resume" });
            return [.. prefix, .. split.Tail];
        }
        var tracks = TechniqueVerification.Join(plan, ids, Frames, model);
        if (tracks == null) return null;
        var free = start + delay + (circle.Length - 1) * Step;
        return Verify(plan, tracks, strokes, old.Min(s => s.Start), Math.Max(a.EndTime, b.EndTime),
            new PlayerMotion(plan.Replay), model, token, trace =>
                splits[0].WaitsForTail(a.Id, trace, free) && splits[1].WaitsForTail(b.Id, trace, free));
    }

    private static IEnumerable<Split> Routes(Chart chart, ChartNote note, double start, double travel, double slack, double scale = 1)
    {
        var path = note.SlidePath!;
        var segment = path.Segments.Count - 1;
        var table = SlideJudgeTables.Get(SlidePath.GetTemplate(path.Segments[segment]).Name);
        if (segment == 0 && table.Queues[0].Length < 4) yield break;

        // 先按舒适速度试划。用掌面实际触区和末区判定偏差确定断点和等待时间。
        var count = Math.Max(2, (int)Math.Ceiling(travel / Step));
        var points = Enumerable.Range(0, count + 1).Select(i =>
            new ContactPoint(start + i * Step, ChartPoint.Lerp(default, path.PointAtDistance((double)i / count), scale))).ToArray();
        var frames = ContactFrames(points, InputChannel.Touch, 0);
        var inputs = new HandReplay([new(HandSide.Left, frames)]).Events;
        var session = new PlaybackSession(chart with { Notes = [note with { Id = 0 }] }, PlayMode.Algorithm, inputs);
        var hit = session.Advance(frames[^1].Time + 2 * Step).SingleOrDefault(e => e.IsFinal);
        if (hit?.DifferenceSeconds is not { } error || -error < slack) yield break;
        var wait = Math.Round(-error / Step) * Step;
        var trace = session.SlideTrace.Where(t => t.Segment == segment && t.Branch == 0).ToArray();
        foreach (var remaining in new[] { 1, 2 })
        {
            // 离屏会再消掉当前按住的一区。取两次推进之间的中点，给掌缘留余量。
            var entry = trace.FirstOrDefault(t => t.RemainingAreas == remaining + 1);
            var exit = trace.FirstOrDefault(t => t.RemainingAreas <= remaining);
            if (entry == null || exit == null) continue;
            var cut = (int)Math.Round(((entry.Time + exit.Time) / 2 - start) / Step);
            if (cut < count / 2 || cut >= count) continue;
            var prefix = frames[..(cut + 1)];
            prefix[^1] = prefix[^1] with { Contacts = [] };
            var tail = frames[cut..].Select(f => f with { Time = f.Time + wait }).ToArray();
            yield return new(prefix, tail);
        }
    }

    private static HandPlan? Schedule(HandPlan plan, ChartNote note, PlannedStroke[] old, Split split,
        PlayerMotion original, HumanMotionModel model, CancellationToken token)
    {
        var first = split.Prefix;
        var tail = split.Tail;
        var preferred = old.FirstOrDefault()?.Hand ?? Side(first[0].Position);
        var lead = plan.Strokes.LastOrDefault(s => s.Start <= first[0].Time &&
            plan.Chart.Notes[s.NoteId] is { Kind: NoteKind.Tap } tap &&
            tap.StartPosition == note.StartPosition && tap.Time >= note.Time && tap.Time <= note.SlideStartTime);
        var entry = lead?.Hand ?? preferred;
        var starts = old.Length == 0 || entry != preferred ? new[] { entry, Other(entry) } : [preferred];
        var keep = plan.Strokes.Where(s => s.NoteId != note.Id).ToList();
        var start = first[0].Time;
        var end = Math.Max(note.EndTime, tail[^1].Time);
        foreach (var hand in starts)
        {
            var originalTracks = plan.Tracks.ToDictionary(t => t.Hand);
            if (hand != preferred && old.Length > 0)
            {
                if (Insert(originalTracks[preferred], preferred, keep, old, [], model) is not { } previous) continue;
                originalTracks[preferred] = previous;
            }
            var track = originalTracks.GetValueOrDefault(hand);
            var replace = hand == preferred ? old : [];
            var stroke = new PlannedStroke(note.Id, hand, start, split.Free, InputChannel.Touch, HandTechnique.Slide)
                { Method = "slide-prepare" };
            // 若一趟短划能塞进最后几拍，先把双手留给夹键。较长的环轨优先清屏。
            var whole = split.Whole();
            var hits = plan.Chart.Notes.Where(n => n.Kind != NoteKind.Slide &&
                n.Time > start && n.Time < whole[0].Time).ToArray();
            if (hits.Length > 0 && (note.SlidePath!.Length <= 2.000001 || hits.All(n => n.Kind == NoteKind.Touch)) &&
                Insert(track, hand, keep, replace, whole, model) is { } late)
            {
                var close = stroke with { Start = whole[0].Time, End = tail[^1].Time, Method = "slide-late" };
                var revised = new Dictionary<HandSide, HandTrack>(originalTracks);
                revised[hand] = late;
                var assigned = new List<PlannedStroke> { close };
                Reassign(plan, stroke with { End = start }, close, [.. keep, close], revised, assigned, model, token);
                if (Verify(plan, revised.Values, assigned, start, end, original, model, token,
                    trace => trace.FirstOrDefault(t => t.NoteId == note.Id && t.RemainingAreas == 0)?.Time >= close.Start)
                    is { } deferred) return deferred;
            }

            var prefix = Insert(track, hand, keep, replace, first, model);
            if (prefix == null) continue;
            // 看尾段落在哪一侧。腾手后原划手可能已经接了别的键。
            var side = Side(tail[tail.Length / 2].Position);
            foreach (var finish in new[] { side, Other(side) })
            {
                var owner = finish == hand ? prefix : originalTracks.GetValueOrDefault(finish);
                if (Insert(owner, finish, keep.Append(stroke), [], tail, model) is not { } completed) continue;
                var tracks = new Dictionary<HandSide, HandTrack>(originalTracks);
                tracks[hand] = prefix;
                tracks[finish] = completed;
                var close = stroke with { Hand = finish, Start = split.Resume, End = tail[^1].Time, Method = "slide-resume" };
                if (plan.Gaps.Count > 0 &&
                    DeferPrefix(plan, tracks, keep, stroke, close, split, model, token) is { } deferredPair)
                    return deferredPair;
                var assigned = new List<PlannedStroke> { stroke, close };
                var arranged = new Dictionary<HandSide, HandTrack>(tracks);
                Reassign(plan, stroke, close, [.. keep, stroke, close], arranged, assigned, model, token);
                bool Accept(IReadOnlyList<SlideTrace> trace) =>
                    split.WaitsForTail(note.Id, trace) &&
                    !trace.Any(t => t.NoteId == note.Id && t.Time < start && t.RemainingAreas <= 2);
                if (assigned.Count > 2 && Verify(plan, arranged.Values, assigned, start, end, original, model, token,
                    Accept) is { } better) return better;
                if (Verify(plan, tracks.Values, [stroke, close], start, end, original, model, token,
                    Accept) is { } regular) return regular;
            }
        }
        return null;
    }

    private static HandPlan? Verify(HandPlan plan, IEnumerable<HandTrack> tracks, List<PlannedStroke> added,
        double start, double end, PlayerMotion original, HumanMotionModel model, CancellationToken token,
        Func<IReadOnlyList<SlideTrace>, bool> accept)
    {
        token.ThrowIfCancellationRequested();
        var candidate = TechniqueVerification.Replace(plan, tracks.OrderBy(t => t.Hand).ToArray(),
            added, model, token, acceptTrace: accept);
        if (candidate == null) return null;
        // 把离屏回正也计入比较，避免把停在对侧的旧等待姿势误当成整段穿臂。
        bool Interferes(HandReplay replay)
        {
            var proposed = new PlayerMotion(replay);
            var delta = 0;
            for (var i = (long)Math.Floor(start / Step); i * Step < end; i++)
            {
                if (PlayerMotion.Overlap(proposed.At(i * Step))) delta++;
                if (PlayerMotion.Overlap(original.At(i * Step))) delta--;
            }
            return delta > 0;
        }
        if (!Interferes(candidate.Replay)) return candidate;
        var recovered = HandPreparation.Improve(candidate, model, token);
        return !Interferes(recovered.Replay) ? candidate : null;
    }

    private static HandSide Side(ChartPoint point) => point.X < 0 ? HandSide.Left : HandSide.Right;

    private static HandSide Other(HandSide hand) => hand == HandSide.Left ? HandSide.Right : HandSide.Left;

    private static HandTrack? Insert(HandTrack? track, HandSide hand, IEnumerable<PlannedStroke> keep,
        PlannedStroke[] old, HandFrame[] frames, HumanMotionModel model) =>
        track == null ? new(hand, frames) : FanSweep.Join(track, keep.Where(s => s.Hand == hand), old, frames, model);

    // 中途原来靠滑轨蹭到的键要恢复独立击打。普通单击按同侧就近接，双押按左右重新分配。
    private static void Reassign(HandPlan plan, PlannedStroke first, PlannedStroke tail, List<PlannedStroke> booked,
        Dictionary<HandSide, HandTrack> tracks, List<PlannedStroke> added, HumanMotionModel model, CancellationToken token)
    {
        var hands = new[] { HandSide.Left, HandSide.Right };
        var middle = plan.Chart.Notes.Where(n => n.Kind != NoteKind.Slide &&
            n.Time >= first.End + Step && Math.Max(n.Time + Pulse, n.EndTime) <= tail.Start - Step).ToArray();
        if (middle.Length == 0) return;
        var linked = booked.Select(s => s.SweepFromNoteId).OfType<int>().ToHashSet();
        linked.UnionWith(plan.Diagnostics!.CoveredDemands.SelectMany(c => c.ActionDemandIds));
        var motions = CreateMotions(plan.Chart with { Notes = middle }, token);
        foreach (var beat in motions.GroupBy(m => Math.Round(m.Note.Time, 7)).OrderBy(g => g.Key))
        {
            var hits = beat.OrderBy(m => m.Points[0].Position.X).ToArray();
            if (hits.Length > 2) continue;
            var prior = booked.Where(s => hits.Any(m => m.Note.Id == s.NoteId)).ToArray();
            if (prior.Length > 1 || prior.Any(s => s.Technique != HandTechnique.Strike || linked.Contains(s.NoteId) ||
                s.Method is not "free" && s.Channel != InputChannel.Button)) continue;
            var from = hits[0].Points[0].Position;
            var side = from.X < 0 ? HandSide.Left : HandSide.Right;
            if (hits.Length == 1 && prior.Length > 0 && (prior[0].Hand == side || side != first.Hand ||
                Math.Abs(from.X) <= model.HandBodyRadiusMillimeters / model.Geometry.JudgementRadiusMillimeters))
                continue;
            // 一拍整体试排。原有长按、扫键和其他滑轨均为不可侵占的预约。
            var remaining = booked.Except(prior).ToList();
            var revised = new Dictionary<HandSide, HandTrack>(tracks);
            var changes = new List<PlannedStroke>();
            var feasible = true;
            foreach (var hand in hands)
            {
                var remove = prior.Where(s => s.Hand == hand).ToArray();
                var hit = hits.Length == 2 ? hits[hand == HandSide.Left ? 0 : 1] :
                    hand == (prior.Length == 0 ? first.Hand : side) ? hits[0] : null;
                if (hit == null && remove.Length == 0) continue;
                var frames = hit == null ? [] : ContactFrames(hit.Points, hit.Channel, 0, hit.Profile);
                var track = Insert(tracks.GetValueOrDefault(hand), hand, remaining, remove, frames, model);
                if (track == null)
                {
                    feasible = false;
                    break;
                }
                revised[hand] = track;
                if (hit != null) changes.Add(new(hit.Note.Id, hand, frames[0].Time, frames[^1].Time, hit.Channel)
                    { Method = "slide-gap-strike" });
            }
            if (!feasible) continue;
            foreach (var pair in revised) tracks[pair.Key] = pair.Value;
            booked.RemoveAll(prior.Contains);
            booked.AddRange(changes);
            added.AddRange(changes);
        }
    }
}
