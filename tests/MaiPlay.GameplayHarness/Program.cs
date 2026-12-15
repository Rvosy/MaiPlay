using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;

internal static class GameplayHarness
{
    // 回放日志沿用最初的字段名，求解与批量报告使用 camelCase。
    private static readonly JsonSerializerOptions ReplayJson = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };
    internal static readonly JsonSerializerOptions ReportJson = new(ReplayJson) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly JsonSerializerOptions CompactJson = new(ReportJson) { WriteIndented = false };

    public static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["--plan" or "--plan-human", var path, var output, ..] => Plan(path, output, args.ElementAtOrDefault(3)),
                ["--baseline", var suite, var root, var output] => HandRegression.Record(suite, root, output),
                ["--regress", var baseline] => HandRegression.Compare(baseline),
                ["--regress", var baseline, var output] => HandRegression.Compare(baseline, output),
                ["--regress", var baseline, var output, var suite, var root] => HandRegression.Compare(baseline, output, suite, root),
                ["--batch" or "--batch-human", var level, var root, var output, ..] =>
                    BatchEvaluation.Run(root, output, Difficulty(level), args.ElementAtOrDefault(4)),
                ["--batch-expert", var root, var output, ..] => BatchEvaluation.Run(root, output, 4, args.ElementAtOrDefault(3)),
                ["--hand-samples", var output, ..] => HandReplaySamples.Write(output, args.ElementAtOrDefault(2)),
                [var path, ..] when !path.StartsWith("--", StringComparison.Ordinal) =>
                    Replay(path, args.ElementAtOrDefault(1), args.ElementAtOrDefault(2)),
                _ => Usage()
            };
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            dotnet run --project tests/MaiPlay.GameplayHarness -- <命令或谱面路径>
              谱面路径 [输入日志.json] [结果.json]
              --plan 谱面路径 输出目录 [难度编号]
              --baseline 清单.json 曲库目录 新基线目录
              --regress 基线目录 [新结果目录 [清单.json 曲库目录]]
              --batch 难度编号 曲库目录 输出目录 [上次的 summary.json]
              --hand-samples 输出目录 [附加歌曲路径]
            """);
        return 1;
    }

    private static int Difficulty(string value) => int.TryParse(value, out var difficulty) && difficulty is >= 1 and <= 7
        ? difficulty : throw new ArgumentException($"难度编号须为 1～7，收到“{value}”。");

    private static int Plan(string path, string output, string? level)
    {
        Directory.CreateDirectory(output);
        try
        {
            var difficulty = level is null ? 4 : Difficulty(level);
            var chart = SimaiParser.LoadSong(path).Charts.SingleOrDefault(c => c.Difficulty == difficulty)
                ?? throw new InvalidDataException($"谱面 {path} 缺少难度 {difficulty}。");
            var watch = Stopwatch.StartNew();
            var plan = HumanPlanner.Plan(chart);
            var diagnostics = plan.Diagnostics!;
            // 密集整曲的缩进日志会超过输入回放的文件大小限制。
            File.WriteAllText(Path.Combine(output, "hands.json"),
                JsonSerializer.Serialize(new InputLog { Hands = plan.Tracks }, CompactJson));
            File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new
            {
                chart.Title, chart.Difficulty, chart.Level, notes = chart.Notes.Count,
                plan.CriticalPerfectCount, plan.PerfectCount, plan.IsAp, plan.IsApPlus, plan.IsDxScoreMax,
                plan.IsExecutable, plan.IsSolved, plan.Achievement, plan.DXScore,
                seconds = watch.Elapsed.TotalSeconds, plan.Strokes, plan.Gaps, diagnostics,
                results = plan.Results.Select(e => new { e.Note.Id, e.Note.Kind, e.Note.Time, e.Note.Source, e.Grade, e.DifferenceSeconds, e.Reason })
            }, ReportJson));
            Console.WriteLine($"{chart.Title}: {plan.Achievement:F4}%，Critical Perfect {plan.CriticalPerfectCount}/{chart.Notes.Count}，模型内可执行 {plan.IsExecutable}，已解 {plan.IsSolved}，{watch.Elapsed.TotalSeconds:F2}s");
            var movement = diagnostics.Movement;
            Console.WriteLine($"手部圆碰撞 {movement.Collisions.Count} 次 / {movement.Collisions.Seconds:F4}s，超速 {movement.SpeedLimitViolations} 段。");
            foreach (var error in plan.Errors.Take(30))
                Console.WriteLine($"#{error.Note.Id} {error.Note.Time:F3}s {error.Note.Source}: {error.Grade} {error.Reason}");
            return plan.IsSolved ? 0 : 2;
        }
        catch (Exception error)
        {
            try
            {
                File.WriteAllText(Path.Combine(output, "failure.json"),
                    JsonSerializer.Serialize(new { status = "未生成完整方案", error = error.Message }));
            }
            catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"无法保存失败报告到 {output}，{writeError.Message}");
            }
            throw;
        }
    }

    private static int Replay(string path, string? input, string? output)
    {
        var song = SimaiParser.LoadSong(path);
        var log = input is null ? new InputLog() : InputLog.Load(input);
        var reports = song.Charts.Select(chart =>
        {
            var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
            var events = session.Advance(session.FinishTime + .1);
            return new
            {
                chart.Title, chart.Difficulty, chart.Level, RuleVersion = InputLog.CurrentRuleVersion,
                session.Completed, session.Missed, session.Remaining, session.Combo,
                Achievement = session.Achievement.DisplayText, session.DXScore, session.MaximumDXScore,
                session.FastCount, session.LateCount,
                Events = events.Select(e => new { NoteId = e.Note.Id, NoteKind = e.Note.Kind, e.Kind, e.Grade, e.Time, e.DifferenceSeconds, e.TimingKind, e.Reason }),
                session.SlideTrace
            };
        });
        var json = JsonSerializer.Serialize(reports, ReplayJson);
        if (output is null) Console.WriteLine(json);
        else
        {
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, json);
            Console.WriteLine(output);
        }
        return 0;
    }
}
