using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

public sealed record HumanPlannerOptions
{
    // 掐键时内屏相对外键的响应差，按两帧估算。零值关闭掐键。
    public double PinchDelaySeconds { get; init; } = 2d / 60;
    public int BeamWidth { get; init; } = 64;
    public int VerificationCandidates { get; init; } = 4;
    public HumanMotionModel MotionModel { get; init; } = new();
}

/// <summary>在同一次搜索中组合各段打法，最终成绩由完整输入回放决定。</summary>
public static partial class HumanPlanner
{
    private const double Epsilon = 1e-8;
    private readonly record struct SweepKey(ChartPoint From, double Departure, HandFrame[] Contact,
        double Start, int Direction, InputChannel Channel);
    private sealed record Action(int DemandId, ChartNote Note, HandSide Hand, InputChannel Channel,
        HandFrame[] Contact, ChartPoint ApproachPosition, double ApproachTime, int? SweepFromNoteId,
        double Start, double End, string Technique, int Pattern, int Direction, int Branch, ContactProfile Profile)
    {
        public bool Continues => SweepFromNoteId.HasValue;
        public bool ContinuesSlide { get; init; }
        public bool FullSlide { get; init; }
        public bool GuidedStrike { get; init; }
        public ContactPoint[]? FullPath { get; init; }
        public Dictionary<SweepKey, HandFrame[]>? SweepCache { get; init; }
        private HandFrame[]? _frames;
        public ChartPoint Last => Contact[^1].Position;
        // 剪枝只需要时位与成本；后续衔接或实际回放用到时才展开轨迹。
        public HandFrame[] Frames => _frames ??= BuildFrames();
        public HandFrame[] CollisionFrames => Continues ? Frames : Contact;

        public ChartPoint PositionAt(double time)
        {
            if (time >= Start) return HumanMotionModel.PositionAt(Contact, time);
            if (time <= ApproachTime) return ApproachPosition;
            return Continues ? HumanMotionModel.PositionAt(Frames, time) :
                ChartPoint.Lerp(ApproachPosition, Contact[0].Position, (time - ApproachTime) / (Start - ApproachTime));
        }

        private HandFrame[] BuildFrames()
        {
            if (ContinuesSlide) return Contact;
            if (SweepCache is null) return [new(ApproachTime, ApproachPosition, []), .. Contact];
            // 同一段扫弧可由不同的前驱分工到达，展开后只读共享。
            var key = new SweepKey(ApproachPosition, ApproachTime, Contact, Start, Direction, Channel);
            if (SweepCache.TryGetValue(key, out var cached)) return cached;
            var count = Math.Max(2, (int)Math.Ceiling((Start - ApproachTime) * PlaybackSession.LogicHz));
            var frames = new HandFrame[count + Contact.Length];
            SweepArc(frames.AsSpan(0, count), ApproachPosition, ApproachTime, Contact[0], Direction, Channel);
            Contact.CopyTo(frames, count);
            return SweepCache[key] = frames;
        }
    }
    private sealed record State(Action? Left, Action? Right, bool Crossed, int Skipped, double Cost,
        State? Parent, Action? Added, GameplayDemand? Gap)
    {
        public CoveredDemand? Covered { get; init; }
    }
    private sealed record Motion(HandFrame[] Frames, double Cost, bool Feasible,
        ContactProfile Profile = ContactProfile.Fingertips, bool FullSlide = false, double? ReleaseBy = null, string? Technique = null,
        ContactPoint[]? FullPath = null);
    // 剪枝只比较参与后续衔接的字段，避免复制两个包含大量可空值的宽键。
    private readonly struct ActionKey(Action? action) : IEquatable<ActionKey>
    {
        private readonly Action? _action = action;
        private static ChartPoint Approach(Action a) => a.Continues
            && a.Channel == InputChannel.Button ? Ring(Math.Atan2(a.ApproachPosition.Y, a.ApproachPosition.X)) : a.ApproachPosition;
        public bool Equals(ActionKey other)
        {
            var a = _action;
            var b = other._action;
            return ReferenceEquals(a, b) || a != null && b != null && ReferenceEquals(a.Contact, b.Contact) &&
                a.DemandId == b.DemandId && a.Start == b.Start && a.End == b.End && a.Direction == b.Direction &&
                a.Pattern == b.Pattern && a.Branch == b.Branch && a.ApproachTime == b.ApproachTime &&
                a.Profile == b.Profile && a.FullSlide == b.FullSlide && a.ContinuesSlide == b.ContinuesSlide &&
                a.GuidedStrike == b.GuidedStrike && Approach(a) == Approach(b);
        }
        public override bool Equals(object? obj) => obj is ActionKey other && Equals(other);
        public override int GetHashCode() => _action is { } a ? HashCode.Combine(a.Contact, a.ApproachTime, a.Direction) : 0;
    }
    private sealed record PassResult(PreparedSearch Search, IReadOnlyDictionary<int, double?>? Hints,
        IReadOnlySet<int>? StrikeOnly, bool Refine, bool Recovery, HandPlan Plan);
    private sealed record PreparedSearch(Dictionary<int, Motion[]> Motions, IReadOnlyList<PatternSegment> Patterns,
        HumanMotionModel Model, IReadOnlyDictionary<int, HandContinuity> Continuity)
    {
        public List<PassResult> Passes { get; } = [];
        public (PassResult Pass, List<State>[] Beams)? Previous { get; set; }
        public IReadOnlySet<int>? CompactChords { get; init; }
        public IReadOnlySet<int>? TimedStrikes { get; init; }
        public TechniquePhrase[] Phrases { get; } = Patterns.Select(p => new TechniquePhrase(p, Model, Continuity)).ToArray();
        public Dictionary<int, Motion> SweepMotions { get; } = new();
        public Dictionary<int, double[]> ButtonTimes { get; } = Patterns.SelectMany(p => p.Demands)
            .Where(d => d.Channel == InputChannel.Button).GroupBy(d => d.Note.StartPosition)
            .ToDictionary(g => g.Key, g => g.Select(d => d.Start).Order().ToArray());
        public Dictionary<(HandFrame[] From, HandFrame[] To), bool> SweepInterference { get; } = new();
        public Dictionary<SweepKey, HandFrame[]> SweepCache { get; } = new();
        public Dictionary<(HandFrame[] Frames, double Shift), HandFrame[]> ShiftedContacts { get; } = new();
        public Dictionary<int, Motion> FullSlides { get; init; } = new();
        public Dictionary<int, int> PreviousSlide { get; init; } = new();
        public Dictionary<int, ChartNote> ChainTails { get; init; } = new();
        public Dictionary<int, GameplayDemand[][]> TailInputs { get; init; } = new();
        public Dictionary<int, Motion[]> ExtraMotions { get; init; } = new();
    }

    public static HandPlan Plan(Chart chart, CancellationToken cancellationToken = default) =>
        Plan(chart, new HumanPlannerOptions(), cancellationToken);

    public static HandPlan Plan(Chart chart, HumanPlannerOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!double.IsFinite(options.PinchDelaySeconds) || options.PinchDelaySeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "内屏相对延迟必须为有限非负秒数。");
        if (options.BeamWidth < 1 || options.VerificationCandidates < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "搜索宽度和核验候选数必须为正数。");
        ArgumentNullException.ThrowIfNull(options.MotionModel);
        cancellationToken.ThrowIfCancellationRequested();
        var plan = PlanAdaptive(chart, options, cancellationToken);
        plan = CenterHold.Improve(plan, options.MotionModel, cancellationToken);
        plan = TouchArc.Improve(plan, options.MotionModel, cancellationToken);
        plan = TouchLines.Improve(plan, options.MotionModel, cancellationToken);
        plan = RepeatSideSweeps(plan, options.MotionModel, cancellationToken);
        plan = SlideExchange.RelaySweeps(plan, options.MotionModel, cancellationToken);
        plan = PalmAlternation.Improve(plan, options.MotionModel, cancellationToken);
        plan = StrikeAlternation.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlidePickup.FromHold(plan, options.MotionModel, cancellationToken);
        plan = SlideFinish.AlignStarts(plan, options.MotionModel, cancellationToken);
        plan = HoldExchange.Improve(plan, options.MotionModel, cancellationToken);
        plan = CenterHold.MakeRoom(plan, options.MotionModel, cancellationToken);
        plan = PinchStrike.Improve(plan, options.MotionModel, options.PinchDelaySeconds, cancellationToken);
        plan = PalmTrill.Improve(plan, options.MotionModel, options.PinchDelaySeconds, cancellationToken);
        plan = FastPairedSweeps(plan, options.MotionModel, cancellationToken);
        plan = PalmGroups.Improve(plan, options.MotionModel, cancellationToken);
        plan = WifiExit.CompleteRims(plan, options.MotionModel, cancellationToken);
        plan = SlideFingers.Improve(plan, options.MotionModel, cancellationToken);
        plan = PalmGroups.AlignTaps(plan, options.MotionModel, cancellationToken);
        return HandPreparation.Improve(plan, options.MotionModel, cancellationToken);
    }

    private static HandPlan PlanRoute(Chart chart, HumanPlannerOptions options, CancellationToken cancellationToken, bool quick)
    {
        var plan = Search(chart, options, cancellationToken, quick);
        plan = FanSweep.Improve(plan, options.MotionModel, cancellationToken);
        plan = AnchoredTouch.Improve(plan, options.MotionModel, cancellationToken);
        plan = WifiExit.Improve(plan, options.MotionModel, cancellationToken);
        plan = FoldedPair.Improve(plan, options.MotionModel, cancellationToken);
        plan = PairedSlides.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlideExchange.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlidePickup.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlideClearance.Improve(plan, options.MotionModel, cancellationToken);
        plan = LoopSlides.Improve(plan, options.MotionModel, cancellationToken);
        plan = SharedSlides.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlideRecovery.Improve(plan, options.MotionModel, cancellationToken);
        plan = SlideFinish.Improve(plan, options.MotionModel, cancellationToken);
        plan = LockedSweep.Improve(plan, options.MotionModel, cancellationToken);
        plan = FinishSweep(plan, options.MotionModel, cancellationToken);
        plan = TouchSweep.Improve(plan, options.MotionModel, cancellationToken);
        plan = ImproveConvergingSweep(plan, options.MotionModel, cancellationToken);
        plan = StrikeRecovery.Improve(plan, options.MotionModel, cancellationToken);
        return SlowSlide.Improve(plan, options.MotionModel, cancellationToken);
    }

    private static HandPlan Search(Chart chart, HumanPlannerOptions options, CancellationToken cancellationToken, bool quick)
    {
        var demands = GameplayDemandCompiler.Compile(chart, cancellationToken);
        var connections = SlideConnections.Analyze(chart);
        var previousSlides = connections.ToDictionary(c => c.NextId, c => c.PreviousId);
        var nextSlides = connections.ToDictionary(c => c.PreviousId, c => c.NextId);
        var chainIds = connections.SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        var notesById = chart.Notes.ToDictionary(n => n.Id);
        var chainTails = chainIds.ToDictionary(id => id, id =>
        {
            while (nextSlides.TryGetValue(id, out var next)) id = next;
            return notesById[id];
        });
        var tailInputs = chainTails.Values.DistinctBy(n => n.Id).ToDictionary(n => n.Id, n => demands
            .Where(d => d.Note.Kind != NoteKind.Slide && d.Start >= n.EndTime - Epsilon)
            .GroupBy(d => Math.Round(d.Start, 7)).Take(2).Select(g => g.ToArray()).ToArray());
        var continuity = HandContinuity.Compile(demands, options.MotionModel.PreferredStrikeIntervalSeconds);
        var sharedPaths = SharedPaths(chart, chainIds, options.MotionModel, cancellationToken);
        var avoidanceNotes = new HashSet<int>();
        // 诊断路线与基础路线从同一初始方案出发，常使用相同的缩掌集合和反馈。
        var contacts = new List<(IReadOnlySet<int> Small, PreparedSearch Prepared)>();
        PreparedSearch PrepareContacts(IReadOnlySet<int> small)
        {
            foreach (var cached in contacts)
                if (small.SetEquals(cached.Small)) return cached.Prepared;
            var motions = CreateMotions(chart, cancellationToken, small).GroupBy(m => m.Note.Id).ToDictionary(g => g.Key,
                g => g.Select(m => PrepareMotion(m, options.MotionModel)).ToArray());
            var fullSlides = chainIds.Count == 0 ? new Dictionary<int, Motion>() :
                CreateMotions(chart with { Notes = chart.Notes.Where(n => chainIds.Contains(n.Id)).ToArray() },
                    cancellationToken, small, chainIds).ToDictionary(m => m.Note.Id,
                    m => Prepare(ContactFrames(m.Points, m.Channel, 0, m.Profile), options.MotionModel)
                        with { Profile = m.Profile, FullSlide = true });
            var extraMotions = new Dictionary<int, Motion[]>(sharedPaths);
            AddHoldClusters(chart, options.MotionModel, extraMotions);
            foreach (var id in avoidanceNotes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var profile = small.Contains(id) ? ContactProfile.Fingertips : ContactProfile.Palm;
                var alternatives = new List<Motion>();
                if (CreateInsetSlideMotion(chart, notesById[id], profile) is { } inset)
                    alternatives.Add(PrepareMotion(inset, options.MotionModel));
                foreach (var bend in new ChartPoint[] { new(.2, 0), new(-.2, 0), new(0, .2), new(0, -.2) })
                    if (CreateBentSlideMotion(chart, notesById[id], profile, bend, .8) is { } bent)
                        alternatives.Add(PrepareMotion(bent, options.MotionModel));
                if (alternatives.Count != 0)
                    extraMotions[id] = [.. sharedPaths.GetValueOrDefault(id, []), .. alternatives];
            }
            var result = new PreparedSearch(motions, PatternAnalyzer.Analyze(demands, d => d.Note.SlidePath is { IsWifi: true }
                ? Math.Max(d.Start, motions[d.Id][0].Frames[0].Time) : motions[d.Id][0].Frames[0].Time), options.MotionModel, continuity)
            {
                FullSlides = fullSlides, PreviousSlide = previousSlides, ChainTails = chainTails, TailInputs = tailInputs,
                ExtraMotions = extraMotions
            };
            contacts.Add((small, result));
            return result;
        }
        var prepared = PrepareContacts(new HashSet<int>());
        var initial = PlanPass(chart, options, prepared, null, cancellationToken);
        // 优先保留已有的外键分工。试算整段的入场、滑动和离场，失败仍可走普通恢复。
        var timed = PlanGuidedPassages(chart, demands, options, prepared, initial, cancellationToken);
        if (timed is { IsSolved: true }) return timed;
        var diagnosed = Recover(chart, options, prepared, initial, PrepareContacts, true, cancellationToken, quick);
        if (diagnosed.IsSolved) return diagnosed;
        if (quick) return timed is not null && Better(timed, diagnosed) ? timed : diagnosed;

        // 局部改善可能改变下一轮误触来源；基础路线从初始方案独立走完，保留原本可完成的音符。
        var basis = Recover(chart, options, prepared, initial, PrepareContacts, false, cancellationToken);
        var previousErrors = basis.Errors.ToDictionary(e => e.Note.Id);
        static bool IsMiss(PlaybackEvent result) => result.Kind == PlaybackEventKind.Miss ||
            result.Grade is AchievementGrade.Miss or AchievementGrade.TooFast;
        var best = !Better(diagnosed, basis) ? basis :
            diagnosed.Diagnostics!.Movement.SatisfiesMotionConstraints != basis.Diagnostics!.Movement.SatisfiesMotionConstraints
                ? diagnosed : diagnosed.Errors.Any(e => !previousErrors.TryGetValue(e.Note.Id, out var previous) ||
                    IsMiss(e) && !IsMiss(previous)) ? basis : diagnosed;
        if (timed is not null && Better(timed, best))
        {
            var existing = best.Errors.ToDictionary(e => e.Note.Id);
            if (timed.Errors.All(e => existing.TryGetValue(e.Note.Id, out var old) && (!IsMiss(e) || IsMiss(old))))
                best = timed;
        }
        if (best.IsSolved) return best;
        var trouble = best.Errors.Select(e => e.Note.Kind == NoteKind.Slide ? e.Note.SlideStartTime : e.Note.Time)
            .Concat(best.Gaps.Select(g => g.Time)).ToArray();
        avoidanceNotes.UnionWith(chart.Notes.Where(n => n.Kind == NoteKind.Slide && n.SlidePath is { IsWifi: false } &&
            trouble.Any(t => t >= n.SlideStartTime - .3 && t <= n.EndTime + .3)).Select(n => n.Id));
        if (avoidanceNotes.Count > 0)
        {
            contacts.Clear(); // 绕行增加了可选轨迹，不能复用原动作集合。
            var avoiding = PrepareContacts(new HashSet<int>());
            var alternate = PlanPass(chart, options, avoiding, null, cancellationToken);
            alternate = Recover(chart, options, avoiding, alternate, PrepareContacts, true, cancellationToken);
            if (Better(alternate, best)) best = alternate;
        }
        return best.IsSolved ? best : TrySharedContacts(chart, options, prepared, best, cancellationToken);
    }

    private static HandPlan Recover(Chart chart, HumanPlannerOptions options, PreparedSearch initialPrepared,
        HandPlan initial, Func<IReadOnlySet<int>, PreparedSearch> prepareContacts, bool diagnosticRecovery,
        CancellationToken cancellationToken, bool quick = false)
    {
        var fingertips = new HashSet<int>();
        var prepared = initialPrepared;
        var best = initial;
        var shifts = new Dictionary<int, double?>();
        for (var attempt = 0; attempt < 2 && !best.IsSolved; attempt++)
        {
            var before = best;
            var smaller = new HashSet<int>(fingertips);
            smaller.UnionWith(PlannerTimingFeedback.FingertipCandidates(best));
            if (smaller.Count > fingertips.Count)
            {
                var smallerPrepared = prepareContacts(smaller);
                var adjusted = PlanPass(chart, options, smallerPrepared, shifts, cancellationToken);
                if (Better(adjusted, best) && (adjusted.Errors.Count < best.Errors.Count ||
                    adjusted.Achievement > best.Achievement || adjusted.Gaps.Count < best.Gaps.Count))
                {
                    best = adjusted;
                    fingertips = smaller;
                    prepared = smallerPrepared;
                }
                if (best.IsSolved) break;
            }
            // 快搜只试一次缩掌。局部重搜和完整路线才展开其他时间反馈。
            if (quick) return best;
            var feedback = PlannerTimingFeedback.DelayedContacts(best);
            var earlier = PlannerTimingFeedback.EarlierContacts(best, includeHeadFeedback: diagnosticRecovery);
            if (feedback.Count == 0 && (!diagnosticRecovery || earlier.Count == 0))
            {
                if (ReferenceEquals(before, best)) break;
                continue;
            }
            var accepted = shifts;
            foreach (var timing in new[]
                     {
                         feedback.ToDictionary(kv => kv.Key, kv => (double?)null),
                         earlier.ToDictionary(kv => kv.Key, kv => (double?)kv.Value),
                         feedback.ToDictionary(kv => kv.Key, kv => (double?)kv.Value)
                     })
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (timing.Count == 0) continue;
                var hints = new Dictionary<int, double?>(shifts);
                foreach (var (id, start) in timing) hints[id] = start;
                // 当前最优方案已经核验过这组时机，不再重复搜索整首谱面。
                if (hints.Count == shifts.Count && hints.All(pair =>
                        shifts.TryGetValue(pair.Key, out var previous) && previous == pair.Value)) continue;
                var adjusted = PlanPass(chart, options, prepared, hints, cancellationToken);
                if (!Better(adjusted, best)) continue;
                best = adjusted;
                accepted = hints;
                if (best.IsSolved) break;
            }
            if (ReferenceEquals(before, best)) break;
            shifts = accepted;
        }
        var sweepBase = best;
        var earlySweeps = PlannerTimingFeedback.InterferingSweeps(sweepBase, includeMaskedContacts: false);
        var allInterference = PlannerTimingFeedback.InterferingSweeps(sweepBase);
        var sweepCandidates = earlySweeps.SetEquals(allInterference) ? new[] { earlySweeps } : [earlySweeps, allInterference];
        foreach (var strikeOnly in sweepCandidates)
        {
            // 持续占键约束可能让其他段失去可行解，两组反馈从同一方案分别核验。
            var candidate = sweepBase;
            if (strikeOnly.Count > 0)
            {
                var adjusted = PlanPass(chart, options, prepared, shifts, cancellationToken, strikeOnly);
                if (Better(adjusted, candidate)) candidate = adjusted;
            }
            if (!candidate.IsSolved && candidate.Gaps.Any(g => chart.Notes[g.NoteId].Kind is NoteKind.Tap or NoteKind.Hold &&
                    candidate.Strokes.Any(s => s.Technique == HandTechnique.Rotation &&
                        (diagnosticRecovery || g.Time > s.Start) &&
                        Math.Abs(g.Time - s.Start) <= 2 * HumanMotionModel.FastSweepIntervalSeconds)))
            {
                // 密集扫键的可行时序可能落在原候选之间，保留原方案后再核验更细的采样。
                var adjusted = PlanPass(chart, options, prepared, shifts, cancellationToken, strikeOnly,
                    refineSweepTiming: true, includeRecoveryTechniques: diagnosticRecovery);
                if (Better(adjusted, candidate)) candidate = adjusted;
            }
            if (Better(candidate, best)) best = candidate;
            if (best.IsSolved) break;
        }
        return best;
    }

    private static HandPlan PlanPass(Chart chart, HumanPlannerOptions options, PreparedSearch prepared,
        IReadOnlyDictionary<int, double?>? shiftHints, CancellationToken cancellationToken,
        IReadOnlySet<int>? strikeOnly = null, bool refineSweepTiming = false, bool includeRecoveryTechniques = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var pass in prepared.Passes)
        {
            if (!ReferenceEquals(pass.Search, prepared) || pass.Refine != refineSweepTiming ||
                pass.Recovery != includeRecoveryTechniques ||
                (pass.StrikeOnly?.Count ?? 0) != (strikeOnly?.Count ?? 0) ||
                (pass.Hints?.Count ?? 0) != (shiftHints?.Count ?? 0)) continue;
            if (strikeOnly is { Count: > 0 } && !strikeOnly.SetEquals(pass.StrikeOnly!)) continue;
            if (shiftHints is { Count: > 0 } && !shiftHints.All(h => pass.Hints!.TryGetValue(h.Key, out var v) && v == h.Value))
                continue;
            return pass.Plan;
        }
        var model = options.MotionModel;
        var coverageProbe = new DemandCoverageProbe(chart);
        var coverageCache = new Dictionary<(ActionKey, ActionKey), (IReadOnlyList<InputEvent> Inputs, Dictionary<int, bool> Results)>();
        State SkipDemand(State state, GameplayDemand demand, int actions, bool checkCoverage = true)
        {
            if (demand.Note.Kind is NoteKind.TouchHold or NoteKind.Touch)
            {
                var anchor = HoldingTogether(state.Left, demand.Note) ? state.Left :
                    HoldingTogether(state.Right, demand.Note) ? state.Right : null;
                if (anchor != null) return Skip(state, demand, 0) with { Covered = new(demand.Id, [anchor.DemandId]) };
            }
            if (!checkCoverage || demand.Note.Kind is not (NoteKind.Tap or NoteKind.Touch or NoteKind.Slide)) return Skip(state, demand, actions);
            Action? Relevant(Action? action) => action is { Channel: InputChannel.Touch } &&
                action.Start <= demand.End + .3 && action.End >= demand.Start - .3 ? action : null;
            var left = Relevant(state.Left);
            var right = Relevant(state.Right);
            // 同拍 Tap 会先消费同区的触摸边沿，不能再拿同一边沿完成 Touch。
            if (demand.Note.Kind == NoteKind.Tap &&
                (Competes(left) || Competes(right))) return Skip(state, demand, actions);
            bool Competes(Action? active) => active?.Note is { Kind: NoteKind.Touch } touch &&
                Math.Abs(touch.Time - demand.Start) < Epsilon && touch.TouchArea == "A" + demand.Target;
            if (left is null && right is null) return Skip(state, demand, actions);
            var key = (new ActionKey(left), new ActionKey(right));
            if (!coverageCache.TryGetValue(key, out var coverage))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tracks = new List<HandTrack>();
                if (left is not null) tracks.Add(new(HandSide.Left, left.Frames));
                if (right is not null) tracks.Add(new(HandSide.Right, right.Frames));
                coverage = (new HandReplay(tracks).Events, new());
                coverageCache.Add(key, coverage);
            }
            if (!coverage.Results.TryGetValue(demand.Id, out var covered))
            {
                cancellationToken.ThrowIfCancellationRequested();
                covered = coverageProbe.IsCoveredByInputs(demand.Note, coverage.Inputs);
                coverage.Results.Add(demand.Id, covered);
            }
            // 已有轨迹顺带完成的需求不增加搜索缺口，最终仍以整曲回放为准。
            return covered ? Skip(state, demand, 0) with
            {
                Covered = new(demand.Id, new[] { left?.DemandId, right?.DemandId }.OfType<int>().ToArray())
            } : Skip(state, demand, actions);
        }
        // 晚出发、同终点同拍收尾的短轨可能正好落在已划长轨上。即使另一手空闲也比较共划，
        // 由实际传感器输入核验，保留独立划法。同起的交叉双轨不属于这种情况。
        static bool SharesTail(Action? active, ChartNote slide) =>
            active?.Note is { SlidePath.IsWifi: false } previous && slide.SlidePath is { IsWifi: false } &&
            (previous.SlideStartTime < slide.SlideStartTime - Epsilon && previous.EndPosition == slide.EndPosition &&
                Math.Abs(previous.EndTime - slide.EndTime) < Epsilon ||
                active.Technique == "shared-path" && slide.SlideStartTime < active.End);

        var motions = prepared.Motions;
        var patterns = prepared.Patterns;
        var sweepMotions = prepared.SweepMotions;
        var shiftedContacts = prepared.ShiftedContacts;
        // 每个候选的时移在尝试分手前就已确定，整轮复用同一份缓冲。
        var offsets = new List<double>();
        var pruning = new BeamPruning(options.BeamWidth, prepared);
        var beam = new List<State> { new(null, null, false, 0, 0, null, null, null) };
        // 时移和禁扫提示只在处理该需求所在配置时读取。保留上一轮各段的完整候选和顺序，
        // 从第一个提示变化的配置重搜。换接触方案、搜索模式或动作集合时从头开始。
        var first = 0;
        List<State>[] beams;
        if (prepared.Previous is { Pass: var last, Beams: var previousBeams } && ReferenceEquals(last.Search, prepared) &&
            last.Refine == refineSweepTiming && last.Recovery == includeRecoveryTechniques)
        {
            beams = previousBeams;
            while (first < patterns.Count && patterns[first].Demands.All(Unchanged)) first++;
            if (first > 0) beam = beams[first - 1];

            bool Unchanged(GameplayDemand d)
            {
                if ((last.StrikeOnly?.Contains(d.Id) == true) != (strikeOnly?.Contains(d.Id) == true)) return false;
                // 显式 null 要求按原拍打，缺省则允许尝试不同的时移。
                if (last.Hints != null && last.Hints.TryGetValue(d.Id, out var start))
                    return shiftHints != null && shiftHints.TryGetValue(d.Id, out var next) && start == next;
                return shiftHints?.ContainsKey(d.Id) != true;
            }
        }
        else beams = new List<State>[patterns.Count];
        for (var patternIndex = first; patternIndex < patterns.Count; patternIndex++)
        {
            var pattern = patterns[patternIndex];
            var alternatives = new List<State>();
            var phrase = prepared.Phrases[patternIndex];
            if (prepared.CompactChords?.Contains(patternIndex) == true)
                AddSharedStrikes(alternatives, beam, prepared, patternIndex);
            var choices = phrase.Candidates(includeRecoveryTechniques);
            foreach (var (technique, inner, timing) in RotationChoices(pattern, choices, model, beam,
                         patternIndex + 1 < patterns.Count ? patterns[patternIndex + 1] : null))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (strikeOnly is not null && pattern.Demands.Where((d, i) => strikeOnly.Contains(d.Id) &&
                        (technique.SweepDirections?[i] ?? technique.SweepDirection) != 0).Any()) continue;
                var local = beam.Where(s => !technique.RequiresSweepContinuation || CanContinueTechnique(s, pattern, technique, shiftHints))
                    .Select(s => s with { Cost = s.Cost + technique.PreferenceCost * pattern.Demands.Count }).ToList();
                if (local.Count == 0) continue;
                foreach (var index in technique.DemandOrder ?? Enumerable.Range(0, pattern.Demands.Count).ToArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var demand = pattern.Demands[index];
                    var step = phrase.Steps[index];
                    var direction = technique.SweepDirections?[index] ?? technique.SweepDirection;
                    var requiresContinuation = direction != 0 && (technique.RequiresSweepContinuation ||
                        index == 1 && pattern.Kind is PatternKind.ChordSweep or PatternKind.HoldSweep &&
                        Math.Abs(demand.Start - pattern.Demands[0].Start) < Epsilon);
                    var motion = motions[demand.Id];
                    if (inner?[index] is { } screen)
                    {
                        motion = [screen];
                        var previous = index - (pattern.Kind == PatternKind.ChordStream ? 2 : 1);
                        if (previous >= 0 && inner[previous] is not null)
                        {
                            step = step with { SweepFrom = pattern.Demands[previous] };
                            requiresContinuation = true;
                        }
                    }
                    else if (direction != 0)
                    {
                        var key = demand.Id;
                        if (!sweepMotions.TryGetValue(key, out var sweep))
                        {
                            sweep = Prepare(SweepFrames(demand), model);
                            sweepMotions.Add(key, sweep);
                        }
                        motion = [sweep];
                    }
                    var motionVariants = MotionVariants(demand, motion, model);
                    // 一圈的末拍常和另一只手构成双押。按之前的接触面继续绕弧，不能跳回外键。
                    if (inner == null && requiresContinuation && demand.Note.Kind == NoteKind.Tap &&
                        local.Any(s => s.Left?.Technique == "screen-rotation" || s.Right?.Technique == "screen-rotation"))
                        motionVariants = [.. motionVariants, [ScreenStep(demand, direction, model)]];
                    if (prepared.FullSlides.TryGetValue(demand.Id, out var fullSlide))
                        motionVariants = new[] { new[] { fullSlide } }.Concat(motionVariants).ToArray();
                    if (prepared.ExtraMotions.TryGetValue(demand.Id, out var extra))
                        motionVariants = motionVariants.Concat(extra.Select(m => new[] { m })).ToArray();
                    var next = new List<State>();
                    var hands = technique.Hands[index] is { } required ? new[] { required } : [HandSide.Left, HandSide.Right];
                    foreach (var state in local)
                    {
                        var assigned = false;
                        foreach (var hand in hands)
                            foreach (var variant in motionVariants)
                            foreach (var shift in variant[0].Technique == "screen-rotation" && requiresContinuation
                                         ? InheritRotationShift(offsets, state, hand)
                                         : CandidateShifts(offsets, demand, variant[0], state, hand, step.Beat, prepared, shiftHints,
                                             refineSweepTiming && direction != 0, timing?[index]))
                            {
                                var candidate = state;
                                for (var branch = 0; branch < variant.Length; branch++)
                                {
                                    var branchHand = branch == 0 ? hand : Other(hand);
                                    candidate = Assign(candidate, demand, variant[branch], branchHand, shift,
                                        variant[branch].Technique ?? technique.Name, patternIndex, step, direction, branch, requiresContinuation,
                                        model, shiftedContacts, prepared);
                                    if (candidate is null) break;
                                }
                                if (candidate is not null)
                                {
                                    next.Add(candidate);
                                    assigned = true;
                                }
                            }
                        // 时机反馈先保留被修正的接触，避免用丢弃 Slide 代替修正其误触。
                        if (!requiresContinuation && (shiftHints is null || !shiftHints.ContainsKey(demand.Id)) &&
                            (!assigned || demand.Note.Kind is not (NoteKind.Hold or NoteKind.TouchHold) ||
                                demand.Note.Kind == NoteKind.TouchHold && (HoldingTogether(state.Left, demand.Note) ||
                                    HoldingTogether(state.Right, demand.Note))))
                            next.Add(SkipDemand(state, demand, motion.Length, checkCoverage: !assigned ||
                                SharesTail(state.Left, demand.Note) || SharesTail(state.Right, demand.Note)));
                    }
                    if (next.Count == 0 && requiresContinuation)
                    {
                        local.Clear();
                        break;
                    }
                    if (next.Count == 0) next.AddRange(local.Select(s => SkipDemand(s, demand, motion.Length)));
                    // 高速双列各有自己的提前量。两手都落定后再比较，避免只凭先枚举的半个双押淘汰可衔接的组合。
                    var midPair = refineSweepTiming && direction != 0 && step.OpensPair;
                    local = midPair ? next : pruning.Select(next);
                }
                alternatives.AddRange(local);
            }
            beam = pruning.Select(alternatives);
            beams[patternIndex] = beam;
            coverageCache.Clear();
            prepared.SweepCache.Clear();
        }

        HandPlan? best = null;
        foreach (var state in beam.Take(options.VerificationCandidates))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (best is { IsSolved: true } && state.Cost >= best.Diagnostics!.MovementCost) continue;
            var plan = Verify(chart, state, patterns, model, cancellationToken, best?.Replay, true, out var retimed);
            // 提前收手可能改变另一条轨的判定。未解时保留这一分工未经调整的轨迹参与比较。
            if (retimed && !plan.IsSolved)
            {
                var original = Verify(chart, state, patterns, model, cancellationToken, plan.Replay, false, out _);
                if (Better(original, plan)) plan = original;
            }
            if (best is null || Better(plan, best)) best = plan;
        }
        var result = new PassResult(prepared, shiftHints, strikeOnly, refineSweepTiming, includeRecoveryTechniques, best!);
        prepared.Passes.Add(result);
        prepared.Previous = (result, beams);
        return best!;
    }

    private static readonly double[] RefinedOffsets = [0, -.00625, .00625, -.0125, .0125];
    private static readonly double[] TouchOffsets = [0, -.025, .025, -.075, .075, -.125, .125];
    private static readonly double[] SlideOffsets = [0, -.06, .06, -.12, .12];
    private static readonly double[] ButtonOffsets = [0, -.0125, .0125];

    private static double[] Shifts(GameplayDemand demand, bool refineSweepTiming)
    {
        if (refineSweepTiming) return RefinedOffsets;
        return demand.Note.Kind switch
        {
            NoteKind.Touch or NoteKind.TouchHold => TouchOffsets,
            NoteKind.Slide => SlideOffsets,
            _ => ButtonOffsets
        };
    }

    private static List<double> CandidateShifts(List<double> offsets, GameplayDemand demand, Motion motion,
        State state, HandSide hand,
        HandContinuity beat, PreparedSearch prepared, IReadOnlyDictionary<int, double?>? hints, bool refineSweepTiming,
        double? pairedShift)
    {
        offsets.Clear();
        if (pairedShift is { } scheduled && hints?.ContainsKey(demand.Id) != true)
        {
            offsets.Add(scheduled);
            return offsets;
        }
        var shifts = hints is not null && hints.TryGetValue(demand.Id, out var requested)
            ? new[] { requested is { } start ? start - motion.Frames[0].Time : 0 }
            : Shifts(demand, refineSweepTiming);
        if (motion.ReleaseBy is { } deadline)
        {
            // 只有整段候选约束复打和起滑同手。按真实释放时刻二次核对，不能抢占按键。
            var strike = hand == HandSide.Left ? state.Left : state.Right;
            if (strike is null || strike.DemandId != beat.Lead?.Id) return offsets;
            var distance = prepared.Model.Geometry.DistanceMillimeters(CabinetGeometry.ButtonFace(strike.Last), motion.Frames[0].Position);
            var travelTime = Math.Max(PlaybackSession.LogicStep, distance / prepared.Model.PreferredSpeedMillimetersPerSecond);
            var first = Math.Max(shifts.Min(), strike.End + travelTime - motion.Frames[0].Time);
            var latest = Math.Min(shifts.Max(), deadline - motion.Frames[^1].Time);
            if (latest >= shifts.Min() && strike.End + Math.Max(PlaybackSession.LogicStep,
                    distance / prepared.Model.MaxSpeedMillimetersPerSecond) <= motion.Frames[0].Time + latest + Epsilon)
                offsets.Add(Math.Min(first, latest));
            return offsets;
        }
        if (prepared.TimedStrikes?.Contains(demand.Id) == true)
            offsets.Add(-HeadJudgements.TapCriticalWindow);
        foreach (var shift in shifts)
        {
            // 同位外键还没到时，提前摸 A 会把这一次触摸边沿交给外键，Touch 自身反而没输入。
            if (shift < 0 && demand.Note.Kind == NoteKind.Touch && demand.Note.TouchArea is ['A', var key] &&
                prepared.ButtonTimes.TryGetValue(key - '0', out var buttons) &&
                ButtonInWindow(buttons, demand.Start + shift, demand.Start - Epsilon)) continue;
            offsets.Add(shift);
        }
        // 同位按键释放后，补入以舒适速度贴到滑轨的时刻，保留原采样范围和显式反馈。
        if (demand.Note.Kind == NoteKind.Slide && beat.Lead is { } origin &&
            (hand == HandSide.Left ? state.Left : state.Right) is { GuidedStrike: true } lead && origin.Id == lead.DemandId)
        {
            var model = prepared.Model;
            var travel = model.Geometry.DistanceMillimeters(lead.Last, motion.Frames[0].Position) / model.PreferredSpeedMillimetersPerSecond;
            var offset = lead.End + Math.Max(PlaybackSession.LogicStep, travel) - motion.Frames[0].Time;
            if (offset > shifts.Min() && offset < shifts.Max() && !HasShift(shifts, offset))
                offsets.Add(offset);
        }
        if (!prepared.PreviousSlide.TryGetValue(demand.Id, out var previousId)) return offsets;
        var before = state.Left?.DemandId == previousId ? state.Left : state.Right?.DemandId == previousId ? state.Right : null;
        if (before is not { FullSlide: true }) return offsets;
        // 判定反馈可产生采样档位之外的时移，后轨仍可继承当前划手的真实出口时刻。
        var inherited = before.End - motion.Frames[0].Time;
        if (!HasShift(shifts, inherited)) offsets.Add(inherited);
        return offsets;

        static bool HasShift(double[] shifts, double value)
        {
            foreach (var shift in shifts)
                if (Math.Abs(shift - value) < Epsilon) return true;
            return false;
        }

        static bool ButtonInWindow(double[] times, double start, double end)
        {
            foreach (var time in times)
            {
                if (time >= end) break;
                if (time > start) return true;
            }
            return false;
        }
    }

    private static State Skip(State state, GameplayDemand demand, int actions) =>
        new(state.Left, state.Right, state.Crossed, state.Skipped + actions, state.Cost, state, null, demand);

    private static Motion Prepare(HandFrame[] frames, HumanMotionModel model)
    {
        double cost = 0;
        for (var i = 1; i < frames.Length; i++)
        {
            var distance = model.Geometry.DistanceMillimeters(frames[i - 1].Position, frames[i].Position);
            var time = frames[i].Time - frames[i - 1].Time;
            if (time <= 0 || distance > time * model.MaxSpeedMillimetersPerSecond + Epsilon)
                return new(frames, 0, false);
            cost += distance / 1000 + distance * distance / (time * model.PreferredSpeedMillimetersPerSecond * model.PreferredSpeedMillimetersPerSecond);
        }
        return new(frames, cost, true);
    }

    private static Motion PrepareMotion(ContactMotion motion, HumanMotionModel model)
    {
        var frames = ContactFrames(motion.Points, motion.Channel, 0, motion.Profile);
        var prepared = Prepare(frames, model) with { Profile = motion.Profile, FullPath = motion.FullPath };
        if (prepared.Feasible || motion.Note.Kind != NoteKind.Slide || motion.Note.SlidePath!.IsWifi) return prepared;
        var peak = frames.Zip(frames.Skip(1), (a, b) =>
            model.Geometry.DistanceMillimeters(a.Position, b.Position) / (b.Time - a.Time)).Max();
        var scale = peak / model.MaxSpeedMillimetersPerSecond * 1.001;
        // 短轨道可以在已有的时机搜索范围内延长，整曲判定仍须实际通过。
        if ((frames[^1].Time - frames[0].Time) * (scale - 1) > .12) return prepared;
        return Prepare(frames.Select(f => f with { Time = frames[0].Time + (f.Time - frames[0].Time) * scale }).ToArray(), model)
            with { Profile = motion.Profile, FullPath = motion.FullPath };
    }

    private static Motion[][] MotionVariants(GameplayDemand demand, Motion[] original, HumanMotionModel model)
    {
        if (demand.Note.SlidePath is { IsWifi: true })
        {
            // 延后双手入屏时仍保留末区时刻，避免为等待扫尾而把整条轨道拖晚。
            return new[] { 0d, .06, .12, .18, .24 }.Select(delay => original.Select(m =>
            {
                var start = m.Frames[0].Time;
                var end = m.Frames[^1].Time;
                if (end - start <= delay + PlaybackSession.LogicStep) return m with { Feasible = false };
                return Prepare(m.Frames.Select(f => f with { Time = f.Time + delay * (end - f.Time) / (end - start) }).ToArray(), model)
                    with { Profile = m.Profile };
            }).ToArray()).ToArray();
        }
        if (demand.Note.Kind is not (NoteKind.Hold or NoteKind.TouchHold)) return [original];
        var frames = original[0].Frames;
        var end = Math.Max(frames[0].Time + .025, frames[^1].Time - .04);
        if (end >= frames[^1].Time - Epsilon) return [original];
        var shortened = Prepare(frames.Where(f => f.Time < end - Epsilon)
            .Append(new(end, HumanMotionModel.PositionAt(frames, end), [])).ToArray(), model);
        // 提前释放只是候选，头尾宽限和持续比例仍由原判定器核验。
        return [original, [shortened with { Cost = shortened.Cost + .1, Profile = original[0].Profile }]];
    }

    private static State? Assign(State state, GameplayDemand demand, Motion motion, HandSide hand, double shift,
        string technique, int pattern, ButtonStep step, int direction, int branch, bool requiresSweepContinuation, HumanMotionModel model,
        Dictionary<(HandFrame[] Frames, double Shift), HandFrame[]> shiftedContacts, PreparedSearch prepared, bool liftSweep = false)
    {
        if (!motion.Feasible) return null;
        var before = hand == HandSide.Left ? state.Left : state.Right;
        var other = hand == HandSide.Left ? state.Right : state.Left;
        var start = motion.Frames[0].Time + shift;
        var end = motion.Frames[^1].Time + shift;
        var inChain = prepared.ChainTails.ContainsKey(demand.Id);
        var hasPrevious = prepared.PreviousSlide.TryGetValue(demand.Id, out var previousId);
        var predecessor = hasPrevious ? before?.DemandId == previousId ? before : other?.DemandId == previousId ? other : null : null;
        var continuesSlide = predecessor == before && before is { FullSlide: true } &&
            Math.Abs(start - before.End) < Epsilon && before.Last.DistanceTo(motion.Frames[0].Position) < Epsilon;
        // 接力后再次入场要重新落手，不能从另一手接管前的旧位置补出一条扫动轨迹。
        var channel = direction == 0 ? demand.Channel : motion.Frames[0].Contacts[0].Channel;
        var continues = !liftSweep && !step.StartsSweep && direction != 0 && before is not null && before.Direction == direction &&
            before.Channel == channel && before.Note.StartPosition != demand.Note.StartPosition &&
            (step.SweepFrom is { } previousKey ? before.DemandId == previousKey.Id :
                before.Pattern == pattern || CanContinueSweep(before, demand, direction, start));
        // 单键紧接双扫，按谱面拍距连一次离键采样都放不下时，从刚按下的键心顺势扫入本列。
        if (!liftSweep && !continues && !requiresSweepContinuation && step.Beat.TwoHandChord &&
            channel == InputChannel.Button && direction != 0 &&
            before is { Direction: 0, Channel: InputChannel.Button, Note.Kind: NoteKind.Tap } &&
            demand.Start - before.Note.Time < Pulse + PlaybackSession.LogicStep &&
            PatternAnalyzer.ButtonStep(before.Note.StartPosition, demand.Note.StartPosition) == direction &&
            CanContinueSweep(before, demand, direction, start) && model.Geometry.DistanceMillimeters(before.Last, motion.Frames[0].Position) >
                (start - before.End) * model.MaxSpeedMillimetersPerSecond)
            continues = true;
        if (requiresSweepContinuation && direction != 0 && !continues) return null;
        var contactFrames = motion.Frames;
        var first = contactFrames[0].Position;
        var from = before?.Last ?? Rest(hand);
        var departure = before?.End ?? Math.Min(0, start - 1);
        if (liftSweep && before is { Note.Kind: NoteKind.Tap })
        {
            // 扫过上一键后抬手越过占用区，再接回同向扫动；实际释放帧替换原来的停留尾部。
            departure = before.Start + PlaybackSession.LogicStep;
            from = before.PositionAt(departure);
        }
        var distance = model.Geometry.DistanceMillimeters(from, first);
        if (continuesSlide)
        {
            departure = start;
            distance = 0;
        }
        else if (continues)
        {
            from = before!.Contact[0].Position;
            departure = before.Start;
            var sweep = RotationAngle(from, first, direction);
            var r0 = SweepRadius(channel, from);
            var r1 = SweepRadius(channel, first);
            // 变半径接力按较大半径的切向速度和径向速度合成上界。
            distance = r0 == r1 ? r0 * model.Geometry.JudgementRadiusMillimeters * sweep :
                double.Hypot(Math.Max(r0, r1) * sweep, r1 - r0) * model.Geometry.JudgementRadiusMillimeters;
        }
        else
        {
            if (start - departure < PlaybackSession.LogicStep - Epsilon) return null;
            // 搜索和轨迹生成使用同一段移动时间，空闲时按舒适速度提前出发。
            var travel = Math.Max(PlaybackSession.LogicStep, distance / model.PreferredSpeedMillimetersPerSecond);
            departure = Math.Max(departure, start - travel);
        }
        if (!continuesSlide && (start <= departure || distance > (start - departure) * model.MaxSpeedMillimetersPerSecond + Epsilon)) return null;
        var otherPosition = other is null ? Rest(Other(hand)) : other.PositionAt(start);
        // 空手可以让出空间。真实的同时接触仍要通过下方的轨迹碰撞检测。
        var idleDuringSweep = step.SweepFrom is not null && continues && (other is null || other.End <= start);
        // 扫动带到星头后，站位已付过代价。只有原手原位复打、接滑才沿用连续动作的姿态权重。
        var follows = before is not null && step.Beat.Lead?.Id == before.DemandId &&
            (before.Continues || before.GuidedStrike);
        // 上一条滑轨也可将手带到复打键。先正常计价从滑尾回到按钮，再以实际到达的手起滑。
        var guidedStrike = demand.Note.Kind == NoteKind.Tap && step.Beat.Lead is { } head && before is not null &&
            (follows || before.Note.Kind == NoteKind.Slide && before.Note.EndPosition == demand.Note.StartPosition &&
                Math.Abs(before.Note.SlideStartTime - head.Time) < Epsilon);
        var transition = continuesSlide
            ? new HumanMotionTransition(true, 0, 0, 0, hand == HandSide.Left ? first.X > otherPosition.X : first.X < otherPosition.X)
            : model.EvaluateTransition(hand, from, departure, first, start, idleDuringSweep ? null : otherPosition,
                distance, inChain || follows ? .1 : 1);
        if (!transition.Feasible) return null;
        // 同刻普通双押保留双手；被持续占用时，Touch 可以在窗口内依次击打。
        if (step.Beat.TwoHandChord && before is not null && before.Note.Kind != NoteKind.Slide && demand.Note.Kind != NoteKind.Slide &&
            Math.Abs(before.Note.Time - demand.Note.Time) < Epsilon &&
            !(before.Note.Kind == NoteKind.Touch && demand.Note.Kind == NoteKind.Touch && other is not null &&
              other.Start < demand.Start - .15 && other.End > demand.Start + .15)) return null;
        // 同一模板的时移与分手、前驱状态无关，整轮搜索只生成一次。
        if (!shiftedContacts.TryGetValue((contactFrames, shift), out var contact))
        {
            contact = new HandFrame[contactFrames.Length];
            for (var i = 0; i < contact.Length; i++)
                contact[i] = contactFrames[i] with { Time = contactFrames[i].Time + shift };
            shiftedContacts.Add((contactFrames, shift), contact);
        }
        var action = new Action(demand.Id, demand.Note, hand, channel, contact, from, departure,
            continues ? before!.DemandId : null,
            start, end, inChain ? continuesSlide ? "one-stroke-continue" : predecessor is not null && predecessor.Hand != hand
                ? "one-stroke-relay" : "one-stroke-entry" : technique, pattern, direction, branch, motion.Profile)
        {
            ContinuesSlide = continuesSlide, FullSlide = motion.FullSlide,
            SweepCache = continues ? prepared.SweepCache : null,
            GuidedStrike = guidedStrike, FullPath = motion.FullPath
        };
        // 连扫抢到后继键或碰到另一只手时，保留抬手越过再落键的候选。
        State? TryLift() => continues && channel == InputChannel.Button && demand.Note.Kind == NoteKind.Tap
            ? Assign(state, demand, motion, hand, shift, technique, pattern, step, direction, branch,
                false, model, shiftedContacts, prepared, liftSweep: true) : null;
        if (continues && SweepsFutureButton(before!, action, prepared)) return TryLift();
        // 并扫接单扫时，前手停在键缝上可能还压着后手即将进入的键。优先让前手先放开。
        var masked = channel == InputChannel.Button && other is { Continues: true, Channel: InputChannel.Button,
            Note.Kind: NoteKind.Tap } && other.End > start - PlaybackSession.LogicStep &&
            other.Start < start && other.Note.Time < demand.Start &&
            PatternAnalyzer.ButtonStep(demand.Note.StartPosition, other.Note.StartPosition) == other.Direction &&
            MasksButton(other, demand.Target);
        // 同屏接触的实体冲突先于成本比较。检查已分配的重叠动作，包括被后续动作替换的历史。
        var coveredFrom = double.PositiveInfinity;
        var airCrossing = false;
        for (var node = state; node is not null; node = node.Parent)
        {
            if (node.Added is not { } occupied || occupied.Hand == hand) continue;
            if (occupied.End <= action.ApproachTime + Epsilon) break;
            // 收手和另一手的入场可能跨过多个动作，须检查整个重叠时间段。
            airCrossing = airCrossing || CrossInFlight(action, occupied, model);
            if (occupied.ApproachTime < end - Epsilon &&
                model.HasCollision(action.CollisionFrames, occupied.CollisionFrames, coveredFrom))
                return TryLift();
            coveredFrom = Math.Min(coveredFrom, occupied.ApproachTime);
        }
        var crossingChange = transition.Crossed != state.Crossed ? (inChain ? .015 : .15) : 0;
        var repeatCost = step.StrikeCost(model, demand, start, before?.Note, before?.Start ?? 0,
            before?.Pattern == pattern, continues);
        // 同键守手时，换手要承担额外的对位成本，实际位移和交叉仍由转移计算。
        if (step.Beat.KeepKeyFrom is { } repeatId && other?.Note.Id == repeatId)
            repeatCost += model.RepetitionCost(demand.Start - other.Note.Time);
        // 相邻双押接快速长扫时，远手跨过近手起扫会穿过双押中缝。保留近手沿弧出发的优势。
        if (direction != 0 && !continues && before is { Channel: InputChannel.Button } &&
            other is { Channel: InputChannel.Button } && other.Note.Duration <= Pulse &&
            Math.Abs(before.Note.Time - other.Note.Time) < Epsilon &&
            demand.Start - before.Note.Time <= HumanMotionModel.FastSweepIntervalSeconds &&
            PatternAnalyzer.ButtonStep(before.Note.StartPosition, other.Note.StartPosition) == direction &&
            PatternAnalyzer.ButtonStep(other.Note.StartPosition, demand.Note.StartPosition) == direction)
            repeatCost += HumanMotionModel.CrossingClearanceCost;
        // 接力是初次搜索中的正常候选。有限代价允许后续接键的收益抵消交接操作。
        var seamCost = predecessor is null ? 0 : continuesSlide ? 0 : predecessor.Hand != hand ? .65 : 1.3;
        var turnCost = before is null || continues || continuesSlide ? 0 : ExitTurnCost(before, first, start, model);
        // 两手各留一次让路成本。允许无法顺势回位的段落选择交叉。
        var clearanceCost = airCrossing || masked ? HumanMotionModel.CrossingClearanceCost : 0;
        // 整掌时移会同时带偏多个触区，按偏离的击打时长计价，仍保留错峰落掌的候选。
        var timingCost = motion.Technique is "cluster-hold" or "cluster-touch"
            ? Math.Abs(shift) / Pulse : Math.Abs(shift) * 3;
        var cost = clearanceCost + transition.Cost + motion.Cost + timingCost + crossingChange +
            repeatCost + seamCost + turnCost + (liftSweep ? .25 : 0);
        return new(hand == HandSide.Left ? action : state.Left, hand == HandSide.Right ? action : state.Right,
            transition.Crossed, state.Skipped, state.Cost + cost, state, action, null);
    }

    private static bool MasksButton(Action other, string target)
    {
        foreach (var finger in other.Contact[0].Contacts)
            if (ContactMapper.AreasAt(InputChannel.Button,
                new(other.Last.X + finger.Offset.X, other.Last.Y + finger.Offset.Y), finger.Radius).Contains(target))
                return true;
        return false;
    }

    // 离屏直移段的相对位置是线性的。两手左右换位时的高度差可直接解出。
    // 这里只衡量额外抬手让路的风险，判定接触碰撞仍由独立的硬约束检查。
    private static bool CrossInFlight(Action a, Action b, HumanMotionModel model)
    {
        if (a.Continues || b.Continues || a.ContinuesSlide || b.ContinuesSlide) return false;
        // 同起的双滑可先交换分工来错开实接触，保留两种入场布局供轨迹碰撞检查。
        if (a.Note.Kind == NoteKind.Slide && b.Note.Kind == NoteKind.Slide &&
            Math.Abs(a.Note.SlideStartTime - b.Note.SlideStartTime) < Epsilon) return false;
        var start = Math.Max(a.ApproachTime, b.ApproachTime);
        var end = Math.Min(a.Start, b.Start);
        if (end <= start) return false;
        return model.CrossInFlight(a.PositionAt(start), a.PositionAt(end), b.PositionAt(start), b.PositionAt(end));
    }

    private static double ExitTurnCost(Action before, ChartPoint next, double arrival, HumanMotionModel model)
    {
        var contact = before.Contact;
        if (contact.Length < 2) return 0;
        var a = contact[^2];
        var b = contact[^1];
        var vx = (b.Position.X - a.Position.X) / (b.Time - a.Time);
        var vy = (b.Position.Y - a.Position.Y) / (b.Time - a.Time);
        var dx = next.X - b.Position.X;
        var dy = next.Y - b.Position.Y;
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (speed < Epsilon || distance < Epsilon) return 0;
        var reversal = Math.Max(0, -(vx * dx + vy * dy) / (speed * distance));
        return .35 * reversal * speed * model.Geometry.JudgementRadiusMillimeters /
            model.PreferredSpeedMillimetersPerSecond / Math.Max(.1, arrival - before.End);
    }

    // 只用于剪枝，不累加到动作成本；后续动作到来后仍按实际轨迹计算。
    private static double TailLookahead(State state, PreparedSearch prepared, HumanMotionModel model)
    {
        if (prepared.ChainTails.Count == 0) return 0;
        var active = state.Left is { } a && prepared.ChainTails.ContainsKey(a.DemandId) ? a : null;
        if (state.Right is { } b && (active == null || b.Start > active.Start) &&
            prepared.ChainTails.ContainsKey(b.DemandId)) active = b;
        if (active is null) return 0;
        var tail = prepared.ChainTails[active.DemandId];
        var groups = prepared.TailInputs[tail.Id];
        if (groups.Length == 0) return 0;
        var progress = Math.Max(state.Left?.Start ?? double.NegativeInfinity, state.Right?.Start ?? double.NegativeInfinity);
        var upcoming = groups.Where(g => g[0].Start > progress + Epsilon).ToArray();
        if (upcoming.Length == 0) return 0;
        (ChartPoint Position, double Time) Exit(HandSide hand)
        {
            var action = hand == HandSide.Left ? state.Left : state.Right;
            if (action == active && active.DemandId != tail.Id)
                return (tail.SlidePath!.PointAt(1), tail.EndTime);
            return (action?.Last ?? Rest(hand), action?.End ?? 0);
        }
        var left = Exit(HandSide.Left);
        var right = Exit(HandSide.Right);
        double Cost((ChartPoint Position, double Time) from, GameplayDemand demand)
        {
            var to = demand.Channel == InputChannel.Button ? SlidePath.ButtonPosition(demand.Note.StartPosition, CabinetGeometry.ButtonRadius)
                : TouchCentre(demand.Note.TouchArea);
            var distance = model.Geometry.DistanceMillimeters(from.Position, to);
            var duration = Math.Max(PlaybackSession.LogicStep, demand.Start - from.Time);
            var excess = Math.Max(0, distance / duration / model.PreferredSpeedMillimetersPerSecond - 1);
            return .15 * Math.Pow(distance / model.Geometry.JudgementRadiusMillimeters, 2) / Math.Min(duration, 1) + .15 * excess * excess;
        }
        var total = 0d;
        foreach (var group in upcoming)
        {
            var first = group[0];
            if (group.Length >= 2)
                total += Math.Min(Cost(left, first) + Cost(right, group[1]), Cost(right, first) + Cost(left, group[1]));
            else total += Math.Min(Cost(left, first), Cost(right, first));
        }
        return total;
    }

    private static bool CanContinueTechnique(State state, PatternSegment pattern, TechniqueCandidate technique,
        IReadOnlyDictionary<int, double?>? shiftHints)
    {
        for (var i = 0; i < pattern.Demands.Count; i++)
        {
            var direction = technique.SweepDirections?[i] ?? technique.SweepDirection;
            if (direction == 0) continue;
            var demand = pattern.Demands[i];
            var start = shiftHints?.GetValueOrDefault(demand.Id) ?? demand.Start;
            bool Continues(Action? before) => before is not null && before.Direction == direction &&
                CanContinueSweep(before, demand, direction, start);
            if (!Continues(state.Left) && !Continues(state.Right)) return false;
        }
        return true;
    }

    private static bool CanContinueSweep(Action before, GameplayDemand demand, int direction, double start)
    {
        if (before.Note.Kind != NoteKind.Tap || demand.Note.Kind is not (NoteKind.Tap or NoteKind.Hold)) return false;
        var steps = ((demand.Note.StartPosition - before.Note.StartPosition) * direction + 8) % 8;
        return steps is 1 or 2 && start > before.Start &&
            start - before.Start <= HumanMotionModel.FastSweepIntervalSeconds * steps + Epsilon;
    }

    private static bool SweepsFutureButton(Action before, Action action, PreparedSearch prepared)
    {
        var from = before.Note.StartPosition;
        var steps = ((action.Note.StartPosition - from) * action.Direction + 8) % 8;
        if (steps < 2) return false;
        var key = (before.Contact, action.Contact);
        if (prepared.SweepInterference.TryGetValue(key, out var hit)) return hit;
        HandReplay? replay = null;
        for (var i = 1; i < steps; i++)
        {
            var middle = (from - 1 + i * action.Direction + 8) % 8 + 1;
            if (!prepared.ButtonTimes.TryGetValue(middle, out var times)) continue;
            var index = Array.BinarySearch(times, action.Note.Time + Epsilon);
            index = index < 0 ? ~index : index + 1;
            if (index == times.Length) continue;
            var safe = PlannerTimingFeedback.LastTickBeforeEarlyWindow(times[index]);
            if (action.Start <= safe) continue;
            // 四指依次跨过空键，整排手指都应在后续复打的早窗前进入，否则抬手越过。
            replay ??= new HandReplay([new(action.Hand, action.Frames)]);
            var area = middle.ToString();
            if (replay.Events.Any(e => e.IsDown && e.Area == area && e.Time <= action.Start &&
                e.Time > safe + HeadJudgements.BoundaryTolerance))
                return prepared.SweepInterference[key] = true;
        }
        return prepared.SweepInterference[key] = false;
    }

    private static HandPlan Verify(Chart chart, State state, IReadOnlyList<PatternSegment> patterns,
        HumanMotionModel model, CancellationToken token, HandReplay? baseline, bool allowTransfers, out bool retimed)
    {
        var actions = new List<Action>();
        var skipped = new List<GameplayDemand>();
        var covered = new List<CoveredDemand>();
        for (var node = state; node is not null; node = node.Parent)
        {
            if (node.Added is { } added) actions.Add(added);
            if (node.Gap is { } gap) skipped.Add(gap);
            if (node.Covered is { } coverage) covered.Add(coverage);
        }
        actions.Reverse();
        var tracks = BuildTracks(actions, allowTransfers ? model : null, out var releases);
        retimed = releases.Count > 0;
        // 同一轮的候选常共享前半段关键帧。只重建变化区间的输入，判定仍从头完整回放。
        var replay = new HandReplay(tracks, baseline);
        var (results, achievement, dxScore) = PlanVerification.Replay(chart, replay, token);
        var failed = results.Where(e => e.Grade != AchievementGrade.Perfect).Select(e => e.Note.Id).ToHashSet();
        var strokes = actions.Select(a => new PlannedStroke(a.DemandId, a.Hand, a.Start, releases.GetValueOrDefault(a.DemandId, a.End), a.Channel,
            a.Direction != 0 ? HandTechnique.Rotation : a.Note.Kind == NoteKind.Slide ? HandTechnique.Slide : HandTechnique.Strike)
            { SweepFromNoteId = a.SweepFromNoteId, Method = a.Technique, FullPath = a.FullPath }).OrderBy(a => a.Start).ToArray();
        return new(chart, tracks, replay, strokes, results, achievement, dxScore,
            skipped.Where(d => failed.Contains(d.Id)).DistinctBy(d => d.Id).OrderBy(d => d.Start)
                .Select(d => new HandPlanGap(d.Id, d.Start, d.End, "占手或移动约束下未找到可衔接的动作。" )).ToArray())
        {
            Diagnostics = new(model.Analyze(tracks, strokes), state.Cost,
                patterns.GroupBy(p => p.Kind).Select(g => new PatternOutcome(g.Key, g.Count(),
                    g.Count(p => p.Demands.All(d => !failed.Contains(d.Id))))).ToArray(),
                actions.GroupBy(a => a.Technique).ToDictionary(g => g.Key, g => g.Count()))
            {
                SlideConnections = MaiPlay.Core.SlideConnections.Measure(chart, tracks, strokes, model.Geometry),
                CoveredDemands = covered.Where(c => !failed.Contains(c.DemandId)).OrderBy(c => c.DemandId).ToArray()
            }
        };
    }

    private static HandTrack[] BuildTracks(IReadOnlyList<Action> actions, HumanMotionModel? model,
        out Dictionary<int, double> releases)
    {
        releases = new();
        var tracks = new List<HandTrack>();
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
        {
            var ordered = actions.Where(a => a.Hand == hand).ToArray();
            if (ordered.Length == 0) continue;
            var frames = new List<HandFrame>();
            for (var i = 0; i < ordered.Length; i++)
            {
                var action = ordered[i];
                // 起点不动，缩短上一个动作给换面留时间。同步记录实际释放，后续统一核验整段轨迹。
                if (model is not null && i > 0 && TransferRelease(ordered[i - 1], action, model) is { } lift)
                {
                    var previous = ordered[i - 1];
                    releases[previous.DemandId] = lift;
                    var scale = (lift - previous.Start) / (previous.End - previous.Start);
                    frames[^1] = frames[^1] with { Time = lift };
                    for (var j = frames.Count - 2; j >= 0 && frames[j].Time > previous.Start; j--)
                        frames[j] = frames[j] with { Time = previous.Start + (frames[j].Time - previous.Start) * scale };
                    frames.AddRange(action.Contact);
                    continue;
                }
                // 连续扫键从上一键的接触帧开始，替换那一键原定的抬手。
                while (frames.Count > 0 && frames[^1].Time >= action.Frames[0].Time - Epsilon) frames.RemoveAt(frames.Count - 1);
                frames.AddRange(action.Frames);
            }
            frames.Add(new(frames[^1].Time + .25, frames[^1].Position, []));
            tracks.Add(new(hand, frames));
        }
        return tracks.ToArray();
    }

    private static bool Better(HandPlan candidate, HandPlan before)
    {
        var a = candidate.Diagnostics!;
        var b = before.Diagnostics!;
        if (a.Movement.Collisions.Count != b.Movement.Collisions.Count) return a.Movement.Collisions.Count < b.Movement.Collisions.Count;
        if (a.Movement.SpeedLimitViolations != b.Movement.SpeedLimitViolations) return a.Movement.SpeedLimitViolations < b.Movement.SpeedLimitViolations;
        if (candidate.Errors.Count != before.Errors.Count) return candidate.Errors.Count < before.Errors.Count;
        if (candidate.Achievement != before.Achievement) return candidate.Achievement > before.Achievement;
        if (candidate.Gaps.Count != before.Gaps.Count) return candidate.Gaps.Count < before.Gaps.Count;
        return a.MovementCost < b.MovementCost;
    }

    private static HandFrame[] SweepFrames(GameplayDemand demand)
    {
        var point = SlidePath.ButtonPosition(demand.Note.StartPosition, CabinetGeometry.ButtonRadius);
        var end = demand.Note.Kind == NoteKind.Hold
            ? Math.Max(demand.Start + Pulse, demand.End - Math.Min(.04, demand.Note.Duration * .1)) : demand.Start + Pulse;
        return [new(demand.Start, point, Fingers(point, InputChannel.Button)), new(end, point, [])];
    }

    private static HandSide Other(HandSide hand) => hand == HandSide.Left ? HandSide.Right : HandSide.Left;
    private static ChartPoint Rest(HandSide hand) => new(hand == HandSide.Left ? -.5 : .5, .5);
    private static ChartPoint Ring(double angle) => new(CabinetGeometry.ButtonRadius * Math.Cos(angle), CabinetGeometry.ButtonRadius * Math.Sin(angle));
    private static double RotationAngle(ChartPoint from, ChartPoint to, int direction) =>
        ((Math.Atan2(to.Y, to.X) - Math.Atan2(from.Y, from.X)) * direction + 2 * Math.PI) % (2 * Math.PI);
}
