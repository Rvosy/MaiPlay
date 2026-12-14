using MaiPlay.Rendering;

namespace MaiPlay.Core;

/// <summary>慢星和补尾排定后，空出来的手可以接走密集折返中的间拍。</summary>
internal static class StrikeAlternation
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        if (plan.Tracks.Count != 2) return plan;
        var notes = plan.Chart.Notes;
        var strokes = plan.Strokes;
        var paired = notes.Where(n => n.Kind != NoteKind.Slide).GroupBy(n => n.Time)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var linked = plan.Diagnostics!.CoveredDemands.SelectMany(c => c.ActionDemandIds).ToHashSet();
        bool Single(PlannedStroke s) => s is { Technique: HandTechnique.Strike, Channel: InputChannel.Button } &&
            notes[s.NoteId] is { Kind: NoteKind.Tap, IsStar: false } n && !paired.Contains(n.Time) && !linked.Contains(s.NoteId);

        bool Follows(PlannedStroke a, PlannedStroke b) =>
            a.Hand == b.Hand && Single(b) && notes[b.NoteId].Time > notes[a.NoteId].Time &&
            notes[b.NoteId].Time - notes[a.NoteId].Time < model.PreferredStrikeIntervalSeconds;
        for (var i = 0; i + 2 < strokes.Count; i++)
        {
            var first = strokes[i];
            if (!Single(first) || !Follows(first, strokes[i + 1]) || !Follows(strokes[i + 1], strokes[i + 2]) ||
                notes[first.NoteId].StartPosition != notes[strokes[i + 2].NoteId].StartPosition ||
                notes[first.NoteId].StartPosition == notes[strokes[i + 1].NoteId].StartPosition) continue;
            token.ThrowIfCancellationRequested();
            // 两端保留原手，不拆相邻动作的衔接。同一手的折返段只试排一次。
            var end = i + 2;
            while (end + 2 < strokes.Count && Follows(strokes[end], strokes[end + 1]) &&
                   Follows(strokes[end + 1], strokes[end + 2])) end += 2;
            var run = strokes.Skip(i).Take(end - i + 1).ToArray();
            plan = Share(plan, run, model, token) ?? plan;
            i = end;
        }
        return plan;
    }

    private static HandPlan? Share(HandPlan plan, PlannedStroke[] run, HumanMotionModel model, CancellationToken token)
    {
        var hand = run[0].Hand;
        var other = hand == HandSide.Left ? HandSide.Right : HandSide.Left;
        var start = run[0].Start;
        var end = run[^1].End;
        if (plan.Strokes.Any(s => s.Hand == other && s.Start < end && s.End > start)) return null;

        // 只搬移完整的独立按下和松开，不改变时机、手型，也不从连扫里截帧。
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        var index = 0;
        var stay = new List<HandFrame>();
        var move = new List<HandFrame>();
        var added = new PlannedStroke[run.Length];
        for (var i = 0; i < run.Length; i++)
        {
            var s = run[i];
            while (index < frames.Count && frames[index].Time < s.Start) index++;
            if (index + 1 >= frames.Count || frames[index].Time != s.Start || frames[index].Contacts.Count == 0 ||
                frames[index + 1].Time != s.End || frames[index + 1].Contacts.Count != 0) return null;
            var target = i % 2 == 0 ? stay : move;
            target.Add(frames[index]);
            target.Add(frames[index + 1]);
            added[i] = s with { Hand = i % 2 == 0 ? hand : other, Method = "alternate-return" };
        }

        var ids = run.Select(s => s.NoteId).ToHashSet();
        var tracks = TechniqueVerification.Join(plan, ids, h => h == hand ? stay : move, model);
        if (tracks == null || Peak(tracks) >= Peak(plan.Tracks)) return null;
        var candidate = TechniqueVerification.Replace(plan, tracks, added, model, token);
        if (candidate == null || candidate.Diagnostics!.Movement.TotalDistanceMillimeters >
            plan.Diagnostics!.Movement.TotalDistanceMillimeters) return null;
        var before = new PlayerMotion(plan.Replay);
        var after = new PlayerMotion(candidate.Replay);
        for (var i = (long)Math.Floor(start * PlaybackSession.LogicHz); i <= end * PlaybackSession.LogicHz; i++)
        {
            var t = i / (double)PlaybackSession.LogicHz;
            if (PlayerMotion.Overlap(after.At(t)) && !PlayerMotion.Overlap(before.At(t))) return null;
        }
        return candidate;

        double Peak(IReadOnlyList<HandTrack> pair)
        {
            var peak = 0d;
            foreach (var track in pair)
            for (var i = 1; i < track.Frames.Count; i++)
            {
                var a = track.Frames[i - 1];
                var b = track.Frames[i];
                if (a.Time > end) break;
                if (b.Time < start) continue;
                peak = Math.Max(peak, a.Position.DistanceTo(b.Position) / (b.Time - a.Time));
            }
            return peak;
        }
    }
}
