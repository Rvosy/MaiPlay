using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Rendering;

// 只给本次算法演示加动作。谱面、正式手顺和外部输入日志保留原样。
internal sealed record EndingCelebration(HandReplay Replay, double Start)
{
    private const int Count = 3;
    private const double Delay = .5, Interval = .15, Press = .04, Duration = (Count - 1) * Interval + Press;
    internal IEnumerable<(HandSide Hand, double Start, double End)> Beats =>
        Enumerable.Range(0, Count).Select(i => (HandSide.Right, Start + i * Interval, Start + i * Interval + Press));

    internal static EndingCelebration? Create(HandPlan plan, CancellationToken token)
    {
        if (!plan.IsSolved) return null;
        var notes = plan.Chart.Notes;
        var hold = plan.Strokes.LastOrDefault(s => notes[s.NoteId].Kind == NoteKind.Hold);
        if (hold is not { Hand: HandSide.Left, SweepFromNoteId: not null } ||
            notes[hold.NoteId].StartPosition != 1 || hold.End - hold.Start < Delay + Duration) return null;

        // 双扫同拍收尾，右手已松开。只剩稀疏单点或一笔带过的 Touch 时才庆祝。
        var sweep = plan.Strokes.FirstOrDefault(s => s.Hand == HandSide.Right && s.SweepFromNoteId != null &&
            notes[s.NoteId].Time == notes[hold.NoteId].Time && notes[s.NoteId].Kind == NoteKind.Tap);
        if (sweep == null || sweep.End >= hold.Start + Delay) return null;
        var model = new HumanMotionModel();
        var tail = plan.Strokes.Where(s => notes[s.NoteId].Time > notes[hold.NoteId].Time).ToArray();
        if (tail.Length == 0 || tail[0].Start < hold.End ||
            tail.Any(s => notes[s.NoteId].Kind != NoteKind.Touch &&
                (notes[s.NoteId].Kind != NoteKind.Tap || s.SweepFromNoteId != null))) return null;
        var hits = tail.Where(s => s.SweepFromNoteId == null).ToArray();
        if (hits.Length > 8 || hits.Zip(hits.Skip(1)).Any(p =>
            p.Second.Start - p.First.Start < model.PreferredStrikeIntervalSeconds)) return null;

        var track = plan.Replay.TrackFor(HandSide.Right)!;
        var frames = track.Frames;
        var release = HandReplay.FrameIndexAt(frames, sweep.End);
        if (release < 1 || frames[release].Time != sweep.End || frames[release].Contacts.Count != 0) return null;
        var next = release + 1;
        while (next < frames.Count && frames[next].Contacts.Count == 0) next++;
        var start = hold.Start + Delay;
        if (next < frames.Count && frames[next].Time < start + Duration + model.PreferredStrikeIntervalSeconds)
            return null;

        var key = SlidePath.ButtonPosition(3, CabinetGeometry.ButtonRadius);
        var taps = new List<HandFrame>();
        for (var i = 0; i < Count; i++)
        {
            var t = start + i * Interval;
            taps.Add(new(t, key, Fingers(key, InputChannel.Button)));
            taps.Add(new(t + Press, key, []));
        }
        var right = new HandTrack(HandSide.Right, [
            .. frames.Take(release + 1),
            .. HandPreparation.Flight(track.Hand, frames[release - 1], frames[release], taps, 0, model),
            .. taps,
            .. HandPreparation.Flight(track.Hand, taps[^2], taps[^1], frames, next, model),
            .. frames.Skip(next)]);
        HandTrack[] tracks = [plan.Replay.TrackFor(HandSide.Left)!, right];
        if (tracks.Sum(t => (t.Frames[^1].Time - t.Frames[0].Time) * PlaybackSession.LogicHz +
            t.Frames.Count + 1) > HandReplay.MaximumSamples) return null;
        if (!model.Analyze(tracks).SatisfiesMotionConstraints) return null;
        var replay = new HandReplay(tracks, plan.Replay);
        // 即使两次都拿到 Critical Perfect，也不能让庆祝抢走原谱的按下沿。
        var verified = PlanVerification.Replay(plan.Chart, replay, token);
        return verified.Results.SequenceEqual(plan.Results) ? new(replay, start) : null;
    }
}
