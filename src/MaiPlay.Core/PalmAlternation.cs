using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>反向排列的相邻键对，双手交替用内屏大手对拍或外键短扫。</summary>
internal static class PalmAlternation
{
    public static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var notes = plan.Chart.Notes.Where(n => n.Kind != NoteKind.Slide).OrderBy(n => n.Time).ToArray();
        var limit = Math.Min(model.PreferredStrikeIntervalSeconds, HumanMotionModel.FastSweepIntervalSeconds);
        bool Single(int i) => notes[i] is { Kind: NoteKind.Tap, IsStar: false } n &&
            (i == 0 || notes[i - 1].Time < n.Time) && (i + 1 == notes.Length || notes[i + 1].Time > n.Time);
        bool Fast(int i) => notes[i + 1].Time - notes[i].Time <= limit + 1e-8;
        int Step(int i, int j) => PatternAnalyzer.ButtonStep(notes[i].StartPosition, notes[j].StartPosition);
        bool Pair(int i) => i + 1 < notes.Length && Single(i) && Single(i + 1) && Fast(i) && Math.Abs(Step(i, i + 1)) == 1;

        for (var i = 0; i + 7 < notes.Length; i++)
        {
            if (!Pair(i)) continue;
            var end = i + 2;
            // 两掌不能抢同一个区。每只手至少落两次，排除普通的四键楼梯、交互和整圈。
            while (Pair(end) && Fast(end - 1) && Step(end - 2, end - 1) == -Step(end, end + 1) &&
                   Step(end - 1, end) != 0 && Step(end - 2, end) != 0 && Step(end - 1, end + 1) != 0 &&
                   (end == i + 2 || Math.Abs(Step(end - 4, end)) <= 2))
                end += 2;
            if (end - i < 8) continue;
            token.ThrowIfCancellationRequested();
            // 两键间隔足以沿外键短扫时，保留逐键节奏。接上长扫的最后一组不拆。
            var palms = true;
            for (var j = i + 1; j < end && palms; j++)
                palms = 2 * (notes[j].Time - notes[j - 1].Time) < model.PreferredStrikeIntervalSeconds - 1e-8;
            if (!palms && plan.Strokes.Any(s => s.SweepFromNoteId == notes[end - 1].Id)) end -= 2;
            if (end - i < 8) continue;
            // 最后一掌后常有一颗收尾键。旧手顺可能从末键连扫过去，须一起重接。
            if (palms && end < notes.Length && Single(end) && Fast(end - 1) && (end + 1 == notes.Length || !Fast(end))) end++;
            plan = Play(plan, notes[i..end], palms, model, token) ?? plan;
            i = end - 1;
        }
        return plan;
    }

    private static HandPlan? Play(HandPlan plan, ChartNote[] run, bool palms, HumanMotionModel model, CancellationToken token)
    {
        var ids = run.Select(n => n.Id).ToHashSet();
        if (plan.Diagnostics!.CoveredDemands.Any(c => !ids.Contains(c.DemandId) && c.ActionDemandIds.Any(ids.Contains)) ||
            plan.Strokes.Any(s => ids.Contains(s.NoteId) && s.SweepFromNoteId is { } prev && !ids.Contains(prev)))
            return null;

        var lanes = new[] { new List<HandFrame>(), new List<HandFrame>() };
        var actions = new List<PlannedStroke>();
        var covered = new List<CoveredDemand>();
        // 先按两列掌心的左右位置分手，保留整串起手顺序。
        var side = run.Take(run.Length / 2 * 2).Select((n, i) =>
            SlidePath.ButtonPosition(n.StartPosition).X * (i % 4 < 2 ? 1 : -1)).Sum();
        var first = side > 0 ? HandSide.Right : HandSide.Left;
        var second = first == HandSide.Left ? HandSide.Right : HandSide.Left;
        for (var i = 0; i + 1 < run.Length; i += 2)
        {
            var a = run[i];
            var b = run[i + 1];
            var lane = i / 2 % 2;
            var frames = lanes[lane];
            var hand = lane == 0 ? first : second;
            if (!palms)
            {
                if (b.Time - a.Time < PlaybackSession.LogicStep) return null;
                if (frames.Count > 0 && frames[^1].Time + PlaybackSession.LogicStep > a.Time) return null;
                frames.AddRange(HumanPlanner.ShortSweep(a, b));
                actions.Add(new(a.Id, hand, a.Time, a.Time + Pulse, InputChannel.Button, HandTechnique.Rotation)
                    { Method = "paired-short-sweep" });
                actions.Add(new(b.Id, hand, b.Time, b.Time + Pulse, InputChannel.Button, HandTechnique.Rotation)
                    { Method = "paired-short-sweep", SweepFromNoteId = a.Id });
                continue;
            }
            var from = SlidePath.ButtonPosition(a.StartPosition);
            var to = SlidePath.ButtonPosition(b.StartPosition);
            var centre = ChartPoint.Lerp(from, to, .5);
            var distance = from.DistanceTo(to);
            var axis = new ChartPoint((to.X - from.X) / distance, (to.Y - from.Y) / distance);
            var palm = Contacts(centre, InputChannel.Touch, ContactProfile.Palm, axis);
            // EX 跟随前键同压。普通二音用掌缘起拍，再在一次点按时长内压实整掌。
            var roll = b.IsEx ? 0 : Math.Min(Pulse, b.Time - a.Time);
            var start = b.IsEx ? a.Time : (a.Time + b.Time - roll) / 2;
            var end = start + roll + Pulse;
            if (frames.Count > 0 && frames[^1].Time + PlaybackSession.LogicStep > start) return null;
            if (roll > 0) frames.Add(new(start, centre, [palm.MinBy(c => c.Offset.X * axis.X + c.Offset.Y * axis.Y)!]));
            frames.Add(new(start + roll, centre, palm));
            frames.Add(new(end, centre, []));
            actions.Add(new(a.Id, hand, start, end, InputChannel.Touch) { Method = "palm-pair" });
            covered.Add(new(b.Id, [a.Id]));
        }

        if (run.Length % 2 == 1)
        {
            var tail = run[^1];
            var key = SlidePath.ButtonPosition(tail.StartPosition, CabinetGeometry.ButtonRadius);
            var frames = lanes[actions.Count % 2];
            if (frames[^1].Time + PlaybackSession.LogicStep > tail.Time) return null;
            frames.Add(new(tail.Time, key, Fingers(key, InputChannel.Button)));
            frames.Add(new(tail.Time + Pulse, key, []));
            actions.Add(new(tail.Id, actions.Count % 2 == 0 ? first : second, tail.Time, tail.Time + Pulse, InputChannel.Button));
        }
        var tracks = TechniqueVerification.Join(plan, ids, h => lanes[h == first ? 0 : 1], model);
        if (tracks == null) return null;
        return TechniqueVerification.Replace(plan, tracks, actions, model, token, replaced: ids, covered: covered);
    }
}
