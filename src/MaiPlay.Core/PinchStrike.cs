using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

// 每对只算一次落手。第二音必须由延迟后的真实触摸边沿判定。
internal static class PinchStrike
{
    private readonly record struct Pair(ChartNote Button, ChartNote Screen, HandSide Hand);

    internal static HandPlan Improve(HandPlan plan, HumanMotionModel model, double delay, CancellationToken token)
    {
        if (delay == 0) return plan;
        var notes = plan.Chart.Notes.Where(n => n.Kind != NoteKind.Slide).OrderBy(n => n.Time).ToArray();
        // 只处理每秒超过 20 音的极快段落。响应差与拍距的残差须能落在两个原 CP 窗内。
        bool Fast(double step) => step > 0 && step < .05 - 1e-8 && step * 2 < model.PreferredStrikeIntervalSeconds &&
            Math.Abs(step - delay) <= 2 * (HeadJudgements.TapCriticalWindow - PlaybackSession.LogicStep);
        bool Single(int i) => notes[i] is { Kind: NoteKind.Tap, IsStar: false } &&
            (i == 0 || notes[i - 1].Time < notes[i].Time) && (i + 1 == notes.Length || notes[i + 1].Time > notes[i].Time);
        HandSide Original(ChartNote n) => plan.Strokes.FirstOrDefault(s => s.NoteId == n.Id)?.Hand ?? HandSide.Left;
        for (var i = 0; i + 1 < notes.Length; i++)
        {
            if (!Single(i)) continue;
            var end = i + 1;
            while (end < notes.Length && Single(end) && notes[end].StartPosition == notes[i].StartPosition &&
                   Fast(notes[end].Time - notes[end - 1].Time)) end++;
            // 奇数尾音留给下一段。孤立两连沿用普通交替，只在高速串中处理短纵连。
            end -= (end - i) % 2;
            if (end == i || end - i == 2 && !(i > 0 && Fast(notes[i].Time - notes[i - 1].Time) ||
                end < notes.Length && Fast(notes[end].Time - notes[end - 1].Time))) continue;
            var first = Original(notes[i]);
            var pairs = new List<Pair>();
            for (var j = i; j < end; j += 2)
                pairs.Add(new(notes[j], notes[j + 1], (j - i) % 4 == 0 ? first : Other(first)));
            var swap = pairs.Select(p => p with { Hand = Other(p.Hand) }).ToList();
            plan = Play(pairs) ?? Play(swap) ?? (pairs.Count == 1
                ? Play(pairs, -2 * PlaybackSession.LogicStep) ?? Play(swap, -2 * PlaybackSession.LogicStep)
                : Play(pairs.Select(p => p with { Hand = first }).ToList())) ?? plan;
            i = end - 1;
        }

        // 双押楼梯的两列同时掐。只替换完整双扫，不能从长按或连续扫中间抽走一拍。
        var rows = notes.GroupBy(n => n.Time).Select(g => g.ToArray()).ToArray();
        bool DoubleTap(int i) => i < rows.Length && rows[i].Length == 2 &&
            rows[i].All(n => n is { Kind: NoteKind.Tap, IsStar: false });
        for (var i = 0; i + 3 < rows.Length; i++)
        {
            if (!DoubleTap(i)) continue;
            var pairs = new List<Pair>();
            var direction = 0;
            for (var j = i; DoubleTap(j) && DoubleTap(j + 1) && Fast(rows[j + 1][0].Time - rows[j][0].Time); j += 2)
            {
                if (j > i && !Fast(rows[j][0].Time - rows[j - 1][0].Time)) break;
                var next = rows[j + 1];
                var a = rows[j][0];
                var b = rows[j][1];
                int Step(ChartNote from, ChartNote to) => PatternAnalyzer.ButtonStep(from.StartPosition, to.StartPosition);
                var k = Step(a, next[0]) == Step(b, next[1]) ? 0 : 1;
                var step = Step(a, next[k]);
                if (Math.Abs(step) != 1 || step != Step(b, next[1 - k]) || Original(a) == Original(b)) break;
                if (direction != 0 && (step != direction ||
                    !rows[j - 1].All(prev => rows[j].Any(n => Step(prev, n) == step)))) break;
                direction = step;
                pairs.Add(new(a, next[k], Original(a)));
                pairs.Add(new(b, next[1 - k], Original(b)));
            }
            if (pairs.Count < 4) continue;
            plan = Play(pairs) ?? plan;
            i += pairs.Count - 1;
        }
        return plan;

        HandPlan? Play(List<Pair> pairs, double shift = 0)
        {
            token.ThrowIfCancellationRequested();
            var ids = pairs.SelectMany(p => new[] { p.Button.Id, p.Screen.Id }).ToHashSet();
            if (!TechniqueVerification.SelfContained(plan, ids)) return null;
            var strokes = new List<PlannedStroke>();
            var covered = new List<CoveredDemand>();
            var left = new List<HandFrame>();
            var right = new List<HandFrame>();
            foreach (var (a, b, hand) in pairs)
            {
                var frames = hand == HandSide.Left ? left : right;
                var t = (a.Time + b.Time - delay - PlaybackSession.LogicStep) / 2 + shift;
                if (frames.Count > 0 && frames[^1].Time >= t) return null;
                var step = PatternAnalyzer.ButtonStep(a.StartPosition, b.StartPosition);
                var radial = SlidePath.ButtonPosition(a.StartPosition);
                var edge = step != 0 ? step : (hand == HandSide.Left ? -1 : 1) * Math.Sign(-radial.Y);
                var axis = new ChartPoint(-radial.Y * edge, radial.X * edge);
                // 底部和从下半圈向上爬的楼梯翻腕，拇指压键，四指向上搭入屏内。响应差跟随触屏通道。
                var p = SlidePath.ButtonPosition(a.StartPosition, CabinetGeometry.ButtonRadius);
                p = new(p.X + .07 * axis.X, p.Y + .07 * axis.Y);
                var reverse = a.StartPosition is 4 or 5 || (a.StartPosition, b.StartPosition) is (6, 7) or (3, 2);
                // 同键纵连让两手的拇指分别落在 A 区内侧，留出虎口跨度和另一手的空间。
                // 楼梯需要够到相邻 A 区，沿用靠近外缘的落点。
                var inner = step == 0
                    ? new ChartPoint(.81 * radial.X + .085 * axis.X, .81 * radial.Y + .085 * axis.Y)
                    : SlidePath.Polar(Math.Atan2(radial.Y, radial.X) + step * (Math.PI / 8 + .18), .96);
                if (CabinetGeometry.ButtonFace(p).DistanceTo(inner) + .035 + .04 > 2 * PalmHalfLength ||
                    !ContactMapper.AreasAt(InputChannel.Touch, inner, .04).Contains($"A{b.StartPosition}")) return null;
                var contacts = reverse
                    ? Fingers(inner, InputChannel.Touch).Select(c => c with
                    {
                        Id = "inside-" + c.Id, DelaySeconds = delay, RigidGroup = "pinch-inside",
                        Offset = new(inner.X - p.X + c.Offset.X, inner.Y - p.Y + c.Offset.Y)
                    }).ToArray()
                    : Fingers(p, InputChannel.Button, axis);
                HandContact thumb = reverse ? new("outer-thumb", InputChannel.Button, default, .04) :
                    new("pinch-thumb", InputChannel.Touch, new(inner.X - p.X, inner.Y - p.Y), .04) { DelaySeconds = delay };
                frames.Add(new(t, p, [.. contacts, thumb]));
                frames.Add(new(t + Pulse, p, []));
                strokes.Add(new(a.Id, hand, t, t + Pulse, InputChannel.Button) { Method = step == 0 ? "jack-pinch" : "stair-pinch" });
                covered.Add(new(b.Id, [a.Id]));
            }
            var tracks = TechniqueVerification.Join(plan, ids, h => h == HandSide.Left ? left : right, model);
            return tracks == null ? null : TechniqueVerification.Replace(plan, tracks, strokes, model, token,
                replaced: ids, covered: covered);
        }
    }

    private static HandSide Other(HandSide hand) => hand == HandSide.Left ? HandSide.Right : HandSide.Left;
}
