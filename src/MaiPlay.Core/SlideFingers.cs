namespace MaiPlay.Core;

// 不改变手路和滑速。只替换普通独立轨道，宽覆盖、接力和共划保留原手型。
internal static class SlideFingers
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var shared = plan.Diagnostics!.CoveredDemands.SelectMany(c => c.ActionDemandIds).ToHashSet();
        // Replace 以音符为单位替换动作，不能只替换交接前的半条轨道。
        shared.UnionWith(plan.Strokes.GroupBy(s => s.NoteId).Where(g => g.Count() > 1).Select(g => g.Key));
        shared.UnionWith(plan.Errors.Select(e => e.Note.Id));
        var candidates = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide && s.Method == "free" &&
            !shared.Contains(s.NoteId) && plan.Chart.Notes[s.NoteId].SlidePath is { IsWifi: false } &&
            Math.Abs(s.Start - plan.Chart.Notes[s.NoteId].SlideStartTime) < 1e-8 &&
            plan.Replay.PoseAt(s.Hand, s.Start)?.Contacts is [{ Id: "palm" }]).ToList();
        // 整批重放，若收窄后丢掉末区或影响相邻音符，只撤销相关时段。
        while (candidates.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var tracks = plan.Tracks.Select(Change).ToArray();
            var replay = new HandReplay(tracks);
            var (results, _, _) = PlanVerification.Replay(plan.Chart, replay, token);
            var failed = results.Where(e => e.Grade != AchievementGrade.Perfect &&
                plan.Results.Any(r => r.Note.Id == e.Note.Id && r.Grade != e.Grade)).ToArray();
            if (failed.Length == 0)
                return TechniqueVerification.Replace(plan, tracks,
                    candidates.Select(s => s with { Method = "two-finger-slide" }).ToArray(), model, token) ?? plan;
            if (candidates.RemoveAll(s => failed.Any(e => e.Note.Id == s.NoteId ||
                s.End >= e.Note.Time - HeadJudgements.EarlyInputWindow && s.Start <= e.Note.EndTime + .3)) == 0) break;
        }
        return plan;

        HandTrack Change(HandTrack track)
        {
            var frames = track.Frames.ToArray();
            var i = 0;
            foreach (var s in candidates.Where(s => s.Hand == track.Hand))
            {
                while (i < frames.Length && frames[i].Time < s.Start) i++;
                for (; i < frames.Length && frames[i].Time < s.End; i++)
                {
                    if (frames[i].Contacts is not [{ Id: "palm" }]) continue;
                    frames[i] = frames[i] with { Contacts = track.Hand == HandSide.Left ? Left : Right };
                }
            }
            return track with { Frames = frames };
        }
    }

    private static readonly HandContact[] Left = Pads(1), Right = Pads(-1);
    private static HandContact[] Pads(int sign) =>
    [
        new("index", InputChannel.Touch, new(.035 * sign, 0), .035) { RigidGroup = "slide-tips" },
        new("middle", InputChannel.Touch, new(-.035 * sign, 0), .035) { RigidGroup = "slide-tips" }
    ];
}
