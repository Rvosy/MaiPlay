using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MaiPlay.Core;

internal static class BatchEvaluation
{
    public static int Run(string root, string output, int difficulty, string? retrySummary)
    {
        root = Path.GetFullPath(root);
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        var files = Directory.EnumerateFiles(root, "maidata.txt", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file)).Order().ToArray();
        // 重试只改变参与评估的谱面，新旧曲仍按整库的最新两个版本划分。
        var newVersions = files.Select(VersionOf).OfType<int>().Distinct().OrderDescending().Take(2).ToHashSet();
        if (retrySummary is not null)
        {
            using var previous = JsonDocument.Parse(File.ReadAllText(retrySummary));
            var paths = previous.RootElement.GetProperty("charts").EnumerateArray()
                .Where(c => c.GetProperty("status").GetString() is "partial" or "error")
                .Select(c => c.GetProperty("path").GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            files = files.Where(paths.Contains).ToArray();
        }

        var reports = new Report[files.Length];
        var watch = Stopwatch.StartNew();
        var done = 0;
        var maxScores = 0;
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var relative = files[i];
            var file = Path.Combine(root, relative);
            var report = Evaluate(file, relative, difficulty);
            reports[i] = report;
            var destination = Path.Combine(output, Path.ChangeExtension(relative, ".json"));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, JsonSerializer.Serialize(new
            {
                report, difficulty, report.Version,
                rating = report.Constant is { } level ? (int?)RatingCalculator.Calculate(level, report.Achievement) : null,
                chartSha256 = Fingerprint(file)
            }, GameplayHarness.ReportJson));
            if (report.IsDxScoreMax) Interlocked.Increment(ref maxScores);
            var count = Interlocked.Increment(ref done);
            if (count % 25 == 0 || count == files.Length)
                Console.WriteLine($"{count}/{files.Length} · DX 分理论值 {Volatile.Read(ref maxScores)} · {watch.Elapsed.TotalSeconds:F1}s");
        });

        var eligible = reports.Where(r => r.IsDxScoreMax || r.Status == "partial").ToArray();
        var inspected = eligible.Where(r => r.IsExecutable.HasValue).ToArray();
        var ratings = eligible.Where(r => r.Version.HasValue && r.Constant.HasValue)
            .Select(r => new RatingEntry($"{r.Path}#{difficulty}", r.Title, r.Version!.Value, r.Constant!.Value, r.Achievement)).ToArray();
        var summary = new
        {
            createdAt = DateTimeOffset.Now, root, difficulty, ruleVersion = InputLog.CurrentRuleVersion,
            planner = nameof(HumanPlanner),
            plannerAssemblySha256 = Fingerprint(typeof(HumanPlanner).Assembly.Location),
            newVersions = newVersions.Order().ToArray(), ratingScope = retrySummary is null ? "full-library" : "retry-subset",
            averageAchievement = eligible.Length == 0 ? 0 : eligible.Average(r => r.Achievement),
            totalRating = ratings.Sum(r => r.Rating), ratingExcluded = eligible.Length - ratings.Length,
            best50 = RatingCalculator.SelectBest50(ratings, newVersions),
            maximumBest50 = RatingCalculator.SelectBest50(ratings.Select(r => r with { Achievement = 101 }), newVersions),
            seconds = watch.Elapsed.TotalSeconds, files = reports.Length,
            dxScoreMaxCount = reports.Count(r => r.IsDxScoreMax), partial = reports.Count(r => r.Status == "partial"),
            errors = reports.Count(r => r.Status == "error"), missingDifficulty = reports.Count(r => r.Status == "missing-difficulty"),
            notes = reports.Sum(r => r.Notes), criticalPerfectCount = reports.Sum(r => r.CriticalPerfectCount), perfectCount = reports.Sum(r => r.PerfectCount),
            gaps = reports.Sum(r => r.Gaps.Count), nonCriticalPerfectCount = reports.Sum(r => r.Failures.Count),
            motionInspected = inspected.Length,
            executable = inspected.Length == 0 ? (int?)null : inspected.Count(r => r.IsExecutable == true),
            solved = inspected.Length == 0 ? (int?)null : inspected.Count(r => r.IsSolved == true),
            physicalViolations = inspected.Length == 0 ? (int?)null : inspected.Count(r => r.Collisions > 0 || r.SpeedLimitViolations > 0),
            collisions = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.Collisions),
            collisionSeconds = inspected.Length == 0 ? (double?)null : inspected.Sum(r => r.CollisionSeconds),
            speedLimitViolations = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.SpeedLimitViolations),
            continuousConnections = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.ContinuousConnections),
            relayConnections = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.RelayConnections),
            sameHandBreaks = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.SameHandBreaks),
            sameHandContactGapSeconds = inspected.Length == 0 ? (double?)null : inspected.Sum(r => r.SameHandContactGapSeconds),
            unassignedConnections = inspected.Length == 0 ? (int?)null : inspected.Sum(r => r.UnassignedConnections),
            charts = reports
        };
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, GameplayHarness.ReportJson));
        Console.WriteLine($"难度 {difficulty} 扫描完成：DX 分理论值 {summary.dxScoreMaxCount}，部分完成 {summary.partial}，错误 {summary.errors}，缺少该难度 {summary.missingDifficulty}。B50 {summary.best50.Total}（旧 {summary.best50.OldTotal} + 新 {summary.best50.NewTotal}）。");
        if (inspected.Length > 0)
            Console.WriteLine($"动作已检查 {inspected.Length} 张：模型内可执行 {summary.executable}，已解 {summary.solved}，含物理违例 {summary.physicalViolations}，同手断触接缝 {summary.sameHandBreaks}，接力接缝 {summary.relayConnections}。");
        return summary.partial + summary.errors == 0 ? 0 : 2;
    }

    private static int? VersionOf(string relative)
    {
        var folder = relative.Split(Path.DirectorySeparatorChar, 2)[0];
        return int.TryParse(folder.Split('_', 2)[0], out var version) ? version : null;
    }

    private static string? Fingerprint(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"无法计算 {file} 的 SHA-256，{error.Message}");
            return null;
        }
    }

    private static Report Evaluate(string file, string relative, int difficulty)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            var song = SimaiParser.LoadSong(file);
            var chart = song.Charts.SingleOrDefault(c => c.Difficulty == difficulty);
            if (chart is null) return new(relative, song.Title, "", "missing-difficulty", 0, 0, 0, 0, [], [], null, 0);

            var plan = HumanPlanner.Plan(chart);
            var movement = plan.Diagnostics!.Movement;
            var links = plan.Diagnostics.SlideConnections;
            var sameHand = links.Where(c => c.PreviousHand is not null && c.PreviousHand == c.NextHand).ToArray();
            var failures = plan.Errors.Select(e => new Failure(e.Note.Id, e.Note.Kind, e.Note.Time, e.Note.Source,
                e.Grade, e.DifferenceSeconds, e.Reason)).ToArray();
            return new(relative, chart.Title, chart.Level, plan.IsDxScoreMax ? "dx-score-max" : "partial",
                chart.Notes.Count, plan.CriticalPerfectCount, plan.Achievement, plan.DXScore, plan.Gaps,
                failures, null, timer.Elapsed.TotalSeconds)
            {
                IsAp = plan.IsAp, IsApPlus = plan.IsApPlus, PerfectCount = plan.PerfectCount,
                IsExecutable = plan.IsExecutable, IsSolved = plan.IsSolved,
                Collisions = movement.Collisions.Count, CollisionSeconds = movement.Collisions.Seconds,
                SpeedLimitViolations = movement.SpeedLimitViolations,
                ContinuousConnections = links.Count(c => c.Continuous),
                RelayConnections = links.Count(c => c.IsRelay),
                SameHandBreaks = sameHand.Count(c => !c.Continuous),
                SameHandContactGapSeconds = sameHand.Sum(c => c.ContactGapSeconds),
                UnassignedConnections = links.Count(c => c.PreviousHand is null || c.NextHand is null)
            };
        }
        catch (Exception error)
        {
            return new(relative, Path.GetFileName(Path.GetDirectoryName(file))!, "", "error",
                0, 0, 0, 0, [], [], error.ToString(), timer.Elapsed.TotalSeconds);
        }
    }

    private sealed record Failure(int NoteId, NoteKind Kind, double Time, string Source, AchievementGrade Grade, double? DifferenceSeconds, string Reason);
    private sealed record Report(string Path, string Title, string Level, string Status, int Notes, int CriticalPerfectCount,
        decimal Achievement, int DXScore, IReadOnlyList<HandPlanGap> Gaps, IReadOnlyList<Failure> Failures, string? Error, double Seconds)
    {
        internal int? Version { get; } = VersionOf(Path);
        internal decimal? Constant { get; } = RatingCalculator.ParseConstant(Level);
        public int PerfectCount { get; init; }
        public bool IsAp { get; init; }
        public bool IsApPlus { get; init; }
        public bool IsDxScoreMax => Status == "dx-score-max";
        public bool? IsExecutable { get; init; }
        public bool? IsSolved { get; init; }
        public int? Collisions { get; init; }
        public double? CollisionSeconds { get; init; }
        public int? SpeedLimitViolations { get; init; }
        public int? ContinuousConnections { get; init; }
        public int? RelayConnections { get; init; }
        public int? SameHandBreaks { get; init; }
        public double? SameHandContactGapSeconds { get; init; }
        public int? UnassignedConnections { get; init; }
    }
}
