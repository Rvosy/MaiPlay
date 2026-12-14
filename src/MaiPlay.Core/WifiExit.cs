using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>复打后或借同拍 Touch 双掌下拉 Wi-Fi，预留离屏分手接下一拍外键的时间。</summary>
internal static class WifiExit
{
    private const double Epsilon = 1e-8;

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var notes = plan.Chart.Notes;
        foreach (var wifi in notes.Where(n => n.SlidePath?.IsWifi == true))
        {
            token.ThrowIfCancellationRequested();
            var at = wifi.SlideStartTime;
            var others = notes.Where(n => n.Kind == NoteKind.Slide && n.Id != wifi.Id &&
                Math.Abs(n.SlideStartTime - at) < Epsilon).ToArray();
            var failed = plan.Results.Any(e => e.Note.Id == wifi.Id && e.Grade != AchievementGrade.Perfect);
            // 直星与扇形共用中路，末端要送到 A 区。同向的 Touch 列可随双掌一起带过。
            if (others is [{ SlidePath.Segments: [{ Shape: "-" }] } line] &&
                line.StartPosition == wifi.StartPosition && line.EndPosition == wifi.EndPosition &&
                Math.Abs(line.EndTime - wifi.EndTime) < Epsilon &&
                (failed || plan.Errors.Any(e => e.Note.Id == line.Id)))
                plan = PullThrough(plan, wifi, line, model, token) ?? plan;
            if (others.Length > 0) continue;
            if (failed && notes.Any(n => n.Kind == NoteKind.Touch && n.Time > at && n.Time <= wifi.EndTime) &&
                PullThrough(plan, wifi, null, model, token) is { } pulled)
            {
                plan = pulled;
                continue;
            }
            var touches = notes.Where(n => n.Kind == NoteKind.Touch && Math.Abs(n.Time - at) < Epsilon).ToArray();
            if (!failed && touches.Length == 0 && !notes.Any(n => n.Kind == NoteKind.Tap &&
                n.StartPosition == wifi.StartPosition && Math.Abs(n.Time - at) < Epsilon))
            {
                plan = PullToRim(plan, wifi, model, token) ?? plan;
                continue;
            }
            // 抢判风险跟实际收手时刻有关。若漏划的是 Wi-Fi 本身，下一拍更远也应尝试拉完。
            var release = plan.Strokes.Where(s => s.NoteId == wifi.Id).Select(s => s.End).DefaultIfEmpty(wifi.EndTime).Max();
            var next = notes.Where(n => n.Kind is NoteKind.Tap or NoteKind.Hold && n.Time > at + Epsilon).MinBy(n => n.Time);
            if (next == null || !failed && next.Time > release + HeadJudgements.EarlyInputWindow) continue;
            var chord = notes.Where(n => n.Kind is NoteKind.Tap or NoteKind.Hold && Math.Abs(n.Time - next.Time) < Epsilon)
                .OrderBy(n => SlidePath.ButtonPosition(n.StartPosition).X).ToArray();
            if (chord.Length > 2) continue;
            bool Exit(int id) => chord.Any(n => n.Id == id);
            var strikes = plan.Strokes.Where(s => Exit(s.NoteId)).ToArray();
            // A 区有时会意外吃掉两键。只在没有独立落键时补双押，已有的长按和分手不改。
            if (strikes.Length == 0)
            {
                if (next.Time > release + HeadJudgements.EarlyInputWindow ||
                    chord.Length != 2 || chord.Any(n => n.Kind != NoteKind.Tap)) continue;
            }
            else if (strikes.Length != chord.Length || strikes.DistinctBy(s => s.Hand).Count() != chord.Length ||
                strikes.DistinctBy(s => s.NoteId).Count() != chord.Length ||
                !failed && !plan.Errors.Any(e => Exit(e.Note.Id))) continue;
            plan = TryExit(plan, wifi, chord, strikes, touches, model, token);
        }
        return plan;
    }

    // 向下的扇形保留原来的起落手时刻，双掌并排。先推到圆心，再加速带到三个末区。
    private static HandPlan? PullToRim(HandPlan plan, ChartNote wifi, HumanMotionModel model, CancellationToken token)
    {
        if (wifi.EndPosition is not (4 or 5)) return null;
        var strokes = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        if (strokes.Length != 2 || strokes[0].Hand == strokes[1].Hand ||
            Math.Abs(strokes[0].Start - strokes[1].Start) > Epsilon ||
            Math.Abs(strokes[0].End - strokes[1].End) > Epsilon) return null;
        var ids = new HashSet<int> { wifi.Id };
        if (!TechniqueVerification.SelfContained(plan, ids)) return null;
        var down = SlidePath.ButtonPosition(wifi.EndPosition);
        var start = strokes[0].Start;
        var duration = strokes[0].End - PlaybackSession.LogicStep - start;
        // 已有全判的短推掌。只有加速段仍在舒适滑速内，才把双掌多送到外圈。
        const double driveStart = .73, driveEnd = .91, from = -.04, to = .51;
        if ((to - from) * model.Geometry.JudgementRadiusMillimeters >
            (driveEnd - driveStart) * duration * model.PreferredSpeedMillimetersPerSecond) return null;
        var tracks = TechniqueVerification.Join(plan, ids, hand =>
        {
            // 朝尾区一侧的手略微领先，让掌根先压到中间 A 区，另一手再带齐外侧。
            var side = hand == HandSide.Left ? -1 : 1;
            ContactPoint At(double fraction, double reach) => SweepPalm(start + duration * fraction,
                new(down.X * reach + side * .33, down.Y * reach + side * Math.Sign(down.X) * .04), hand);
            var last = At(1, .73);
            return ContactFrames([At(0, -.74), At(driveStart, from), At(driveEnd, to), last,
                last with { Time = strokes[0].End }], InputChannel.Touch, 0);
        }, model);
        return tracks == null ? null : TechniqueVerification.Replace(plan, tracks,
            strokes.Select(s => s with { Method = "wifi-through", FullPath = null }).ToArray(), model, token);
    }

    private static HandPlan TryExit(HandPlan plan, ChartNote wifi, ChartNote[] chord, PlannedStroke[] strikes,
        ChartNote[] touches, HumanMotionModel model, CancellationToken token)
    {
        var touchIds = touches.Select(n => n.Id).ToHashSet();
        var old = plan.Strokes.Where(s => s.NoteId == wifi.Id || touchIds.Contains(s.NoteId)).ToArray();
        var keep = plan.Strokes.Where(s => s.NoteId != wifi.Id && !touchIds.Contains(s.NoteId)).ToArray();
        double Onset(PlannedStroke stroke)
        {
            var note = plan.Chart.Notes[stroke.NoteId];
            return note.Kind == NoteKind.Slide ? note.SlideStartTime : note.Time;
        }
        var down = SlidePath.ButtonPosition(wifi.EndPosition);
        var axis = new ChartPoint(down.Y, -down.X);
        HandSide[] hands = [HandSide.Left, HandSide.Right];
        var start = wifi.SlideStartTime;
        var finish = wifi.EndTime;
        var preferred = start;
        var paths = hands.Select(hand =>
            WifiPalm(down, axis, (hand == HandSide.Left ? -1 : 1) * Math.Sign(axis.X), 0, 1, .35)).ToArray();
        for (var i = 0; i < hands.Length; i++)
        {
            var path = paths[i];
            var hand = hands[i];
            var before = keep.Where(s => s.Hand == hand && Onset(s) <= wifi.SlideStartTime + Epsilon).MaxBy(s => s.End);
            if (before != null)
            {
                if (plan.Replay.PoseAt(hand, before.End) is not { } pose) return plan;
                var from = pose.Position;
                if (before.Channel == InputChannel.Button) from = CabinetGeometry.ButtonFace(from);
                var approach = model.Geometry.DistanceMillimeters(from, path[0].Position);
                var pull = model.Geometry.DistanceMillimeters(path[0].Position, path[1].Position);
                start = Math.Max(start, before.End + Math.Max(PlaybackSession.LogicStep, approach / model.MaxSpeedMillimetersPerSecond));
                preferred = Math.Max(preferred, before.End + (wifi.EndTime - before.End) * approach / (approach + pull));
            }
            var strike = strikes.FirstOrDefault(s => s.Hand == hand);
            if (strike == null && strikes.Length != 0) continue;
            var key = strike == null ? chord[i] : plan.Chart.Notes[strike.NoteId];
            var exit = SlidePath.ButtonPosition(key.StartPosition, CabinetGeometry.ButtonFaceRadius);
            var depart = model.Geometry.DistanceMillimeters(path[1].Position, exit) / model.MaxSpeedMillimetersPerSecond;
            finish = Math.Min(finish, (strike?.Start ?? key.Time) - depart - PlaybackSession.LogicStep);
        }
        var probe = new DemandCoverageProbe(plan.Chart);
        var targets = touches.Prepend(wifi);
        var covered = touches.Select(n => new CoveredDemand(n.Id, [wifi.Id])).ToArray();
        // 先按进掌和拉动的路程分配时间。若掌沿擦到下一拍的 A 区，再提前入场或赶在抢判窗口前收手。
        var deadline = PlannerTimingFeedback.LastTickBeforeEarlyWindow(chord[0].Time);
        foreach (var (enter, end) in new[] { (Math.Max(preferred, start), finish), (start, finish), (start, deadline) }.Distinct())
        {
            if (end > finish || enter + PlaybackSession.LogicStep >= end) continue;
            var local = paths.Select((p, i) => new HandTrack(hands[i], ContactFrames(
                [p[0] with { Time = enter }, p[1] with { Time = end }, p[2] with { Time = end + PlaybackSession.LogicStep }],
                InputChannel.Touch, 0))).ToArray();
            var inputs = new HandReplay(local).Events;
            if (inputs.Any(e => e.IsDown && e.Time > deadline && chord.Any(n => e.Area == $"A{n.StartPosition}")) ||
                !probe.IsCoveredTogether(targets, inputs)) continue;
            var tracks = new List<HandTrack>();
            var added = new List<PlannedStroke>();
            for (var i = 0; i < hands.Length; i++)
            {
                var hand = hands[i];
                var frames = local[i].Frames.ToList();
                added.Add(new(wifi.Id, hand, enter, frames[^1].Time, InputChannel.Touch, HandTechnique.Slide) { Method = "wifi-exit" });
                if (strikes.Length == 0)
                {
                    var key = chord[i];
                    var target = SlidePath.ButtonPosition(key.StartPosition, CabinetGeometry.ButtonRadius);
                    frames.AddRange(ContactFrames([new(key.Time, target), new(key.Time + Pulse, target)],
                        InputChannel.Button, 0, ContactProfile.Fingertips));
                    added.Add(new(key.Id, hand, key.Time, key.Time + Pulse, InputChannel.Button) { Method = "wifi-exit-button" });
                }
                var track = FanSweep.Join(plan.Replay.TrackFor(hand), keep.Where(s => s.Hand == hand),
                    old.Where(s => s.Hand == hand).ToArray(), frames.ToArray(), model);
                if (track == null) break;
                tracks.Add(track);
            }
            if (tracks.Count != 2) continue;
            // 确认整谱中同拍 Touch 也全部达到 CP，才把原先逐个点按改记为覆盖。
            if (TechniqueVerification.Replace(plan, tracks.ToArray(), added, model, token,
                replaced: touchIds, covered: covered) is { } result) return result;
        }
        return plan;
    }

    private static HandPlan? PullThrough(HandPlan plan, ChartNote wifi, ChartNote? line, HumanMotionModel model,
        CancellationToken token)
    {
        var touches = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Touch && n.Time >= wifi.SlideStartTime - Epsilon &&
            n.Time <= wifi.EndTime + Epsilon).ToArray();
        var ids = touches.Select(n => n.Id).Append(wifi.Id).ToHashSet();
        var covered = touches.Select(n => new CoveredDemand(n.Id, [wifi.Id])).ToList();
        if (line != null)
        {
            ids.Add(line.Id);
            covered.Add(new(line.Id, [wifi.Id]));
        }
        var down = SlidePath.ButtonPosition(wifi.EndPosition);
        var axis = new ChartPoint(down.Y, -down.X);
        var reach = line == null ? .35 : SlidePath.TouchPosition("A" + wifi.EndPosition).DistanceTo(default);
        var start = wifi.SlideStartTime;
        var paths = new Dictionary<HandSide, ContactPoint[]>();
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
        {
            var path = WifiPalm(down, axis, (hand == HandSide.Left ? -1 : 1) * Math.Sign(axis.X), 0, 1, reach);
            paths.Add(hand, path);
            var previous = plan.Strokes.Where(s => s.Hand == hand && !ids.Contains(s.NoteId) &&
                plan.Chart.Notes[s.NoteId].Time <= wifi.SlideStartTime + Epsilon).MaxBy(s => s.End);
            if (previous == null) continue;
            var from = HumanMotionModel.PositionAt(plan.Replay.TrackFor(hand)!.Frames, previous.End);
            var travel = model.Geometry.DistanceMillimeters(from, path[0].Position) / model.MaxSpeedMillimetersPerSecond;
            start = Math.Max(start, previous.End + travel + PlaybackSession.LogicStep);
        }
        var minimum = (reach + .8) * model.Geometry.JudgementRadiusMillimeters / model.MaxSpeedMillimetersPerSecond;
        var end = Math.Max(start + minimum + PlaybackSession.LogicStep, wifi.EndTime);
        var release = end + PlaybackSession.LogicStep;
        var tracks = TechniqueVerification.Join(plan, ids, hand =>
        {
            var path = paths[hand];
            return ContactFrames([path[0] with { Time = start }, path[1] with { Time = end },
                path[2] with { Time = release }], InputChannel.Touch, 0);
        }, model);
        if (tracks == null) return null;
        var added = paths.Keys.Select(h => new PlannedStroke(wifi.Id, h, start, release, InputChannel.Touch,
            HandTechnique.Slide) { Method = "wifi-through" }).ToArray();
        return TechniqueVerification.Replace(plan, tracks, added, model, token, replaced: ids, covered: covered);
    }
}
