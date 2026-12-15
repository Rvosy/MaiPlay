using MaiPlay.Core;

internal sealed record StrokeSnapshot(int NoteId, HandSide Hand, double Start, double End, InputChannel Channel,
    HandTechnique Technique, int? SweepFromNoteId, string Contact)
{
    // 取接触段中点的实际手型，避免仅凭候选名称把一次重命名算成动作变化。
    internal static StrokeSnapshot From(PlannedStroke stroke, HandReplay replay)
    {
        var pose = replay.PoseAt(stroke.Hand, (stroke.Start + stroke.End) / 2);
        var contacts = pose?.Contacts ?? [];
        var contact = contacts.Any(c => c.Channel != stroke.Channel) ? "混合接触" :
            contacts.FirstOrDefault()?.RigidGroup switch
            {
                "slide-tips" => "双指",
                "palm-pair" => "对拍",
                "palm" => "横掌",
                "spread" or "spread-inward" => "分指",
                "fingers" => "指尖",
                _ => contacts.Count == 0 ? "离屏" : contacts[0].Id == "palm" ? "掌面" : $"{contacts.Count} 触点"
            };
        return new(stroke.NoteId, stroke.Hand, stroke.Start, stroke.End, stroke.Channel, stroke.Technique,
            stroke.SweepFromNoteId, contact);
    }
}

internal sealed record NoteSnapshot(int Id, NoteKind Kind, double Time, string Source, AchievementGrade Grade,
    string Reason, double? DifferenceSeconds, bool Gap, StrokeSnapshot[] Strokes, int[] CoveredBy,
    SlideConnectionOutcome? Connection);

internal sealed record HandSummary(bool IsSolved, bool IsExecutable, int CriticalPerfectCount, int DXScore,
    decimal Achievement, int Gaps, double Seconds, HumanMotionMetrics Movement, int OverlapSamples,
    int? FirstOverlapSample);

internal sealed record HandSnapshot(string Key, string Title, string ChartSha256, HandSummary Summary, NoteSnapshot[] Notes)
{
    // 从播放器能读到的轨迹重新生成输入，避免增量回放或导出差异被求解报告掩盖。
    internal static HandSnapshot Capture(string key, string chartSha256, HandPlan plan, string log, double seconds,
        HumanMotionModel model)
    {
        var input = InputLog.Load(log);
        var replay = input.HandReplay ?? new HandReplay(input.Hands);
        var (results, achievement, dxScore) = PlanVerification.Replay(plan.Chart, replay, default);
        var planned = plan.Results.ToDictionary(e => e.Note.Id);
        if (results.Length != plan.Chart.Notes.Count || results.Length != planned.Count ||
            achievement != plan.Achievement || dxScore != plan.DXScore)
            throw new InvalidDataException("独立回放的判定数、达成率或 DX 分与求解结果不一致。");
        foreach (var e in results)
            if (planned[e.Note.Id] != e)
                throw new InvalidDataException($"#{e.Note.Id} 独立回放 {e.Grade} @ {e.Time:R}，求解结果 {planned[e.Note.Id].Grade} @ {planned[e.Note.Id].Time:R}。");

        var diagnostics = plan.Diagnostics! with
        {
            Movement = model.Analyze(input.Hands, plan.Strokes),
            SlideConnections = SlideConnections.Measure(plan.Chart, input.Hands, plan.Strokes, model.Geometry)
        };
        var inspected = plan with { Tracks = input.Hands, Replay = replay, Diagnostics = diagnostics };
        var gaps = plan.Gaps.Select(g => g.NoteId).ToHashSet();
        var strokes = plan.Strokes.OrderBy(s => s.Start).ThenBy(s => s.Hand).ToLookup(s => s.NoteId);
        var covered = diagnostics.CoveredDemands.ToLookup(c => c.DemandId);
        var links = diagnostics.SlideConnections.ToDictionary(c => c.NextId);
        var notes = results.OrderBy(e => e.Note.Id).Select(e =>
        {
            var n = e.Note;
            return new NoteSnapshot(n.Id, n.Kind, n.Time, n.Source, e.Grade, e.Reason, e.DifferenceSeconds,
                gaps.Contains(n.Id), strokes[n.Id].Select(s => StrokeSnapshot.From(s, replay)).ToArray(),
                covered[n.Id].SelectMany(c => c.ActionDemandIds).Distinct().Order().ToArray(), links.GetValueOrDefault(n.Id));
        }).ToArray();

        // 姿势近似单列供复核，不能代替连续的手部圆碰撞检查。
        var pose = PlayerMotion.ForReplay(replay);
        int? firstOverlap = null;
        var overlaps = 0;
        var first = inspected.Tracks.Select(t => t.Frames[0].Time).DefaultIfEmpty().Min();
        var end = inspected.Tracks.Select(t => t.Frames[^1].Time).DefaultIfEmpty().Max();
        for (var sample = (int)Math.Ceiling(first * PlaybackSession.LogicHz); sample * PlaybackSession.LogicStep < end; sample++)
        {
            if (!PlayerMotion.Overlap(pose.At(sample * PlaybackSession.LogicStep))) continue;
            firstOverlap ??= sample;
            overlaps++;
        }
        return new(key, plan.Chart.Title, chartSha256,
            new(inspected.IsSolved, inspected.IsExecutable, plan.CriticalPerfectCount, dxScore, achievement,
                gaps.Count, seconds, diagnostics.Movement, overlaps, firstOverlap), notes);
    }
}

internal enum HandCheckKind { Alternating, PalmPairs, FourKeySweeps, SlideHandoff }

internal sealed record HandCheck(HandCheckKind Kind, int First, int Last)
{
    internal bool Matches(NoteSnapshot[] notes)
    {
        if (First < 0 || Last < First || (First == Last && Kind != HandCheckKind.SlideHandoff) || Last >= notes.Length)
            throw new InvalidDataException($"检查范围无效：{Kind} #{First}–{Last}，谱面共 {notes.Length} 音。");
        var section = notes[First..(Last + 1)];
        if (section.Any(n => n.Gap || n.Grade != AchievementGrade.Perfect)) return false;
        return Kind switch
        {
            HandCheckKind.Alternating => section.All(n => n.Strokes is [{ SweepFromNoteId: null }]) &&
                Alternates(section.Select(n => n.Strokes[0])),
            HandCheckKind.PalmPairs => section.Length >= 4 && section.Length % 2 == 0 && section.Chunk(2).All(pair =>
                pair[0].Strokes is [{ Channel: InputChannel.Touch, Contact: "对拍" }] && pair[1].Strokes.Length == 0 &&
                pair[1].CoveredBy is [var from] && from == pair[0].Id) &&
                Alternates(section.Where((_, i) => i % 2 == 0).Select(n => n.Strokes[0])),
            HandCheckKind.FourKeySweeps => PairedSweeps(section),
            HandCheckKind.SlideHandoff => section.All(n => n.Kind == NoteKind.Slide &&
                n.Strokes is [var first, var last] && first.Hand != last.Hand && first.End < last.Start),
            _ => throw new InvalidDataException($"未知手顺检查：{Kind}")
        };
    }

    private static bool Alternates(IEnumerable<StrokeSnapshot> strokes)
    {
        HandSide? last = null;
        foreach (var stroke in strokes)
        {
            if (stroke.Hand == last) return false;
            last = stroke.Hand;
        }
        return true;
    }

    // 如龙扫的每手连续扫足四键，在中间双押交接。允许两手互换和不同的落手位置。
    private static bool PairedSweeps(NoteSnapshot[] section)
    {
        if (section.Any(n => n.Strokes.Length != 1)) return false;
        var strokes = section.Select(n => n.Strokes[0]).ToArray();
        var chains = new List<(HandSide Hand, int Start, int End)>();
        foreach (var start in strokes.Where(s => s.SweepFromNoteId == null))
        {
            var current = start;
            var length = 1;
            while (strokes.FirstOrDefault(s => s.SweepFromNoteId == current.NoteId &&
                s.Hand == start.Hand && s.Start > current.Start) is { } next)
            {
                current = next;
                length++;
            }
            if (length == 4) chains.Add((start.Hand, start.NoteId, current.NoteId));
        }
        return chains.Count == 2 && chains[0].Hand != chains[1].Hand &&
            section[chains[0].End - section[0].Id].Time == section[chains[1].Start - section[0].Id].Time;
    }
}
