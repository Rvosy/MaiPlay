using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>复打后两掌同步下拉 Wi-Fi，预留离屏分手接下一拍外键的时间。</summary>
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
            if (notes.Any(n => n.Kind == NoteKind.Slide && n.Id != wifi.Id && Math.Abs(n.SlideStartTime - at) < Epsilon) ||
                !notes.Any(n => n.Kind == NoteKind.Tap && n.StartPosition == wifi.StartPosition && Math.Abs(n.Time - at) < Epsilon))
                continue;
            var keys = notes.Where(n => n.Kind is NoteKind.Tap or NoteKind.Hold &&
                n.Time > at + Epsilon && n.Time <= wifi.EndTime + HeadJudgements.EarlyInputWindow).ToArray();
            if (keys.Length == 0) continue;
            var next = keys.Min(k => k.Time);
            var chord = keys.Where(n => Math.Abs(n.Time - next) < Epsilon)
                .OrderBy(n => SlidePath.ButtonPosition(n.StartPosition).X).ToArray();
            if (chord.Length > 2) continue;
            bool Exit(int id) => chord.Any(n => n.Id == id);
            var strikes = plan.Strokes.Where(s => Exit(s.NoteId)).ToArray();
            // A 区有时会意外吃掉两键。只在没有独立落键时补双押，已有的长按和分手不改。
            if (strikes.Length == 0)
            {
                if (chord.Length != 2 || chord.Any(n => n.Kind != NoteKind.Tap)) continue;
            }
            else if (strikes.Length != chord.Length || strikes.DistinctBy(s => s.Hand).Count() != chord.Length ||
                strikes.DistinctBy(s => s.NoteId).Count() != chord.Length ||
                !plan.Errors.Any(e => e.Note.Id == wifi.Id || Exit(e.Note.Id))) continue;
            plan = TryExit(plan, wifi, chord, strikes, model, token);
        }
        return plan;
    }

    private static HandPlan TryExit(HandPlan plan, ChartNote wifi, ChartNote[] chord, PlannedStroke[] strikes,
        HumanMotionModel model, CancellationToken token)
    {
        var old = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        var keep = plan.Strokes.Where(s => s.NoteId != wifi.Id).ToArray();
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
                !probe.IsCoveredByInputs(wifi, inputs)) continue;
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
            if (tracks.Count == 2 && TechniqueVerification.Replace(plan, tracks.ToArray(), added, model, token) is { } result)
                return result;
        }
        return plan;
    }
}
