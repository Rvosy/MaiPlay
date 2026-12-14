using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

/// <summary>一手压住长条，空手沿内屏扫过同向排列的键或触区。</summary>
internal static class LockedSweep
{
    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, CancellationToken token)
    {
        var failed = plan.Errors.Where(e => e.Note.Kind is NoteKind.Tap or NoteKind.Hold or NoteKind.Touch)
            .Select(e => e.Note.Id).ToHashSet();
        if (failed.Count == 0) return plan;
        var holds = plan.Chart.Notes.Where(n => n.Kind == NoteKind.Hold).ToArray();
        if (holds.Length == 0) return plan;
        var demands = GameplayDemandCompiler.Compile(plan.Chart, token);
        var patterns = PatternAnalyzer.Analyze(demands);
        for (var i = 0; i < patterns.Count; i++)
        {
            var first = patterns[i];
            if (SkippedKey(first) is not { } key) continue;
            var held = holds.FirstOrDefault(n => n.StartPosition == key && n.Time < first.Start &&
                n.EndTime >= first.Demands[^1].Start);
            if (held == null || plan.Strokes.FirstOrDefault(s => s.NoteId == held.Id) is not { } anchor) continue;
            var run = new Run();
            var hand = anchor.Hand;
            // 回到空出的原键接长条后，两手职责对调。整串一起排，避免前一次漏按导致后面全程错手。
            var end = i;
            do
            {
                var row = patterns[end++].Demands;
                hand = hand == HandSide.Right ? HandSide.Left : HandSide.Right;
                run.Sweep(hand, row.Take(row.Count - 1).ToArray());
                held = row[^1].Note;
                run.Return(hand, held);
            }
            while (held.Kind == NoteKind.Hold && end < patterns.Count &&
                   patterns[end].Demands[^1].Start <= held.EndTime && SkippedKey(patterns[end]) == held.StartPosition);
            i = end - 1;
            plan = run.Apply(plan, failed, model, token);
        }

        // B 区和 E 区相差半格。换圈时只要方向不变，就由同一掌接着扫。
        for (var i = 0; i < demands.Count; i++)
        {
            if (!Inner(demands[i])) continue;
            var end = i + 1;
            var direction = 0;
            while (end < demands.Count && Inner(demands[end]))
            {
                var gap = demands[end].Start - demands[end - 1].Start;
                var step = SectorStep(demands[end - 1], demands[end]);
                if (gap <= 0 || gap > HumanMotionModel.FastSweepIntervalSeconds ||
                    Math.Abs(step) is not (1 or 2) || direction != 0 && Math.Sign(step) != direction) break;
                direction = Math.Sign(step);
                end++;
            }
            var start = i;
            i = end - 1;
            if (end - start < 3) continue;
            var held = holds.FirstOrDefault(n => n.Time <= demands[start].Start && n.EndTime >= demands[i].Start);
            if (held == null || plan.Strokes.FirstOrDefault(s => s.NoteId == held.Id) is not { } anchor) continue;
            var touches = demands.Skip(start).Take(end - start).ToArray();
            var natural = held.StartPosition <= 4 ? HandSide.Right : HandSide.Left;
            // 整圈收在长条上时，若接力让远手压住长条，后续整串触摸都要从交叉臂下钻过。
            // 让本侧手转完整圈并停在末键外缘，另一手先按同时键，随后专管内侧触摸。
            if (anchor.Hand != natural && anchor.SweepFromNoteId is { } prev &&
                patterns.FirstOrDefault(p => p.Kind == PatternKind.Rotation && p.Demands[^1].Id == prev) is { } entry &&
                entry.Demands.All(d => d.Note is { Kind: NoteKind.Tap, IsStar: false }) &&
                PatternAnalyzer.ButtonStep(entry.Demands[^1].Note.StartPosition, held.StartPosition) == entry.Direction &&
                demands.Where(d => d.Start == held.Time && d.Id != held.Id).ToArray() is [{ Note.Kind: NoteKind.Tap } partner])
            {
                var upright = new Run();
                upright.Sweep(natural, [.. entry.Demands, demands.First(d => d.Id == held.Id)]);
                upright.Return(anchor.Hand, partner.Note);
                upright.Sweep(anchor.Hand, touches);
                var adjusted = upright.Apply(plan, failed, model, token);
                if (adjusted != plan) { plan = adjusted; continue; }
            }
            var run = new Run();
            run.Sweep(anchor.Hand == HandSide.Left ? HandSide.Right : HandSide.Left, touches);
            plan = run.Apply(plan, failed, model, token);
        }
        return plan;

        static bool Inner(GameplayDemand d) => d.Note is { Kind: NoteKind.Touch, TouchArea: ['B' or 'E', _] };
    }

    // 从正上方起每半键为一格。外键、A 和 B 在奇数格，E 在偶数格。
    private static int Sector(GameplayDemand d) => 2 * (d.Target[^1] - '1') + (d.Target[0] == 'E' ? 0 : 1);
    private static int SectorStep(GameplayDemand a, GameplayDemand b) => (Sector(b) - Sector(a) + 24) % 16 - 8;

    private static int? SkippedKey(PatternSegment p)
    {
        if (p.Kind is not (PatternKind.HoldSweep or PatternKind.Stair)) return null;
        var row = p.Demands;
        for (var i = 1; i < row.Count; i++)
        {
            if (row[i - 1].Start >= row[i].Start || row[i - 1].Note is not { Kind: NoteKind.Tap, IsStar: false } ||
                PatternAnalyzer.ButtonStep(row[i - 1].Note.StartPosition, row[i].Note.StartPosition) !=
                (i == row.Count - 1 ? 2 : 1) * p.Direction) return null;
        }
        return (row[^1].Note.StartPosition - p.Direction + 7) % 8 + 1;
    }

    private sealed class Run
    {
        private readonly List<PlannedStroke> _strokes = [];
        private readonly List<HandFrame> _left = [], _right = [];
        private List<HandFrame> Frames(HandSide hand) => hand == HandSide.Left ? _left : _right;

        public void Sweep(HandSide hand, GameplayDemand[] notes)
        {
            var points = new List<ContactPoint>();
            // 掌缘先于掌心触发普通键，给输入采样留一帧。
            var shift = notes.Any(n => n.Note.Kind == NoteKind.Tap && !n.Note.IsEx)
                ? HeadJudgements.TapCriticalWindow - PlaybackSession.LogicStep : 0;
            for (var i = 0; i < notes.Length; i++)
            {
                var n = notes[i];
                var next = i + 1 < notes.Length ? notes[i + 1] : null;
                var start = n.Start + shift;
                var end = next?.Start + shift ?? Math.Max(n.End, start + PlaybackSession.LogicStep);
                // 沿圆弧连续转动。收在长条上时，最后一格逐渐向外展开，给下一圈的手让位。
                var count = next == null ? 1 : (int)Math.Ceiling((end - start) * PlaybackSession.LogicHz);
                var sector = Sector(n);
                var step = next == null ? 0 : SectorStep(n, next);
                var radius = Radius(n);
                var delta = next == null ? 0 : Radius(next) - radius;
                for (var j = 0; j < count; j++)
                {
                    var t = (double)j / count;
                    var point = SlidePath.Polar((sector + step * t - 4) * Math.PI / 8, radius + delta * t);
                    points.Add(new(start + (end - start) * t, point));
                }
                _strokes.Add(new(n.Id, hand, start, end, InputChannel.Touch, HandTechnique.Rotation)
                {
                    Method = "locked-sweep", SweepFromNoteId = i == 0 ? null : notes[i - 1].Id
                });
            }
            points.Add(points[^1] with { Time = _strokes[^1].End });
            Frames(hand).AddRange(ContactFrames(points.ToArray(), InputChannel.Touch, 0));
        }

        private static double Radius(GameplayDemand d) => d.Note.Kind switch
        {
            // B、E 两圈的中心距比掌半径略小。掌心保持在 B 圈，用掌缘扫 E，给压在外侧的手腕让位。
            NoteKind.Touch => SlidePath.TouchPosition("B1").DistanceTo(default),
            NoteKind.Hold => 1,
            _ => SlidePath.TouchPosition("A1").DistanceTo(default)
        };

        public void Return(HandSide hand, ChartNote n)
        {
            // 末跳跨过另一手正在压住的键，抬掌沿弦回位，再独立按下外键。
            var target = SlidePath.ButtonPosition(n.StartPosition, CabinetGeometry.ButtonRadius);
            var end = Math.Max(n.Time + Pulse, n.EndTime);
            Frames(hand).Add(new(n.Time, target, Fingers(target, InputChannel.Button)));
            Frames(hand).Add(new(end, target, []));
            _strokes.Add(new(n.Id, hand, n.Time, end, InputChannel.Button) { Method = "locked-return" });
        }

        public HandPlan Apply(HandPlan plan, HashSet<int> failed, HumanMotionModel model, CancellationToken token)
        {
            var ids = _strokes.Select(s => s.NoteId).ToHashSet();
            if (!ids.Overlaps(failed) || _left.Zip(_left.Skip(1)).Concat(_right.Zip(_right.Skip(1)))
                    .Any(p => p.Second.Time <= p.First.Time) ||
                plan.Diagnostics!.CoveredDemands.Any(c => !ids.Contains(c.DemandId) && c.ActionDemandIds.Any(ids.Contains)) ||
                plan.Strokes.Any(s => s.SweepFromNoteId is { } from && ids.Contains(from) != ids.Contains(s.NoteId))) return plan;
            var tracks = TechniqueVerification.Join(plan, ids, Frames, model);
            return tracks == null ? plan : TechniqueVerification.Replace(plan, tracks, _strokes, model, token) ?? plan;
        }
    }
}
