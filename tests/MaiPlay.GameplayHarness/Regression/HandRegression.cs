using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;

internal sealed record HandCase(string Song, int Difficulty, HandCheck[]? Checks = null)
{
    [JsonIgnore] public string Key => $"{Song}-{Difficulty}";
}

internal sealed record HandRun(int Format, string Suite, string Root, string RuleVersion, string CoreSha256,
    double MaxSpeedMillimetersPerSecond, double HandBodyRadiusMillimeters, double JudgementRadiusMillimeters,
    HandCase[] Cases, string[] Errors);

internal static class HandRegression
{
    private const int Format = 1;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static int Record(string suite, string root, string output) => Execute(suite, root, output, null, null);

    internal static int Compare(string baseline, string? output = null, string? suite = null, string? root = null)
    {
        baseline = Path.GetFullPath(baseline);
        var previous = Read<HandRun>(Path.Combine(baseline, "run.json"));
        if (previous.Format != Format || previous.RuleVersion != InputLog.CurrentRuleVersion || previous.Errors.Length != 0)
            throw new InvalidDataException($"基线版本或判定规则不匹配，或上次运行不完整：{baseline}");
        output ??= Path.Combine("artifacts", "regression", DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff"));
        return Execute(suite ?? previous.Suite, root ?? previous.Root, output, baseline, previous);
    }

    private static int Execute(string suite, string root, string output, string? baseline, HandRun? previous)
    {
        suite = Path.GetFullPath(suite);
        root = Path.GetFullPath(root);
        output = Path.GetFullPath(output);
        var cases = Read<HandCase[]>(suite);
        if (cases.Length == 0 || cases.Any(c => string.IsNullOrWhiteSpace(c.Song) || c.Difficulty is < 1 or > 7) ||
            cases.Select(c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != cases.Length)
            throw new InvalidDataException($"清单为空、谱面重复或曲名、难度无效：{suite}");
        var model = new HumanMotionModel();
        if (previous != null)
        {
            var byKey = cases.ToDictionary(c => c.Key);
            if (cases.Length != previous.Cases.Length || previous.Cases.Any(c =>
                !byKey.TryGetValue(c.Key, out var item) || (c.Checks ?? []).Except(item.Checks ?? []).Any()))
                throw new InvalidDataException("谱面范围不一致或移除了基线中的手顺检查。请用相同清单建立对照。");
            if (model.MaxSpeedMillimetersPerSecond != previous.MaxSpeedMillimetersPerSecond ||
                model.HandBodyRadiusMillimeters != previous.HandBodyRadiusMillimeters ||
                model.Geometry.JudgementRadiusMillimeters != previous.JudgementRadiusMillimeters)
                throw new InvalidDataException("基线与当前的速度上限、手部圆或判定半径不一致，请分别核验运动约束。");
        }
        if (Directory.Exists(output))
            throw new IOException($"结果目录已存在，请使用新目录：{output}");

        var songs = Directory.EnumerateFiles(root, "maidata.txt", SearchOption.AllDirectories)
            .ToLookup(file =>
            {
                var name = Path.GetFileName(Path.GetDirectoryName(file))!;
                return name.Length > 6 && name[6] == '_' && name[..6].All(char.IsAsciiDigit) ? name[..6] : name;
            }, StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(output);
        Console.WriteLine($"手顺回归 · {cases.Length} 张 · {output}");
        var errors = new ConcurrentBag<string>();
        var charts = new ConcurrentBag<ChartChange>();
        var done = 0;
        Parallel.ForEach(cases, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item =>
        {
            try
            {
                var files = songs[item.Song].ToArray();
                if (files.Length != 1)
                    throw new InvalidDataException($"曲库匹配 {files.Length} 首，须能唯一定位。{string.Join(", ", files)}");
                var file = files[0];
                var hash = Fingerprint(file);
                HandSnapshot? before = null;
                if (baseline != null)
                {
                    before = Read<HandSnapshot>(Path.Combine(baseline, item.Key, "snapshot.json"));
                    if (before.Key != item.Key || before.ChartSha256 != hash)
                        throw new InvalidDataException($"基线谱面或源文件指纹不符：{file}");
                }
                var chart = SimaiParser.LoadSong(file).Charts.SingleOrDefault(c => c.Difficulty == item.Difficulty)
                    ?? throw new InvalidDataException($"缺少难度 {item.Difficulty}：{file}");
                var directory = Path.Combine(output, item.Key);
                Directory.CreateDirectory(directory);
                var watch = Stopwatch.StartNew();
                var plan = HumanPlanner.Plan(chart);
                watch.Stop();
                var log = Path.Combine(directory, "hands.json");
                Write(log, new InputLog { Hands = plan.Tracks });
                var snapshot = HandSnapshot.Capture(item.Key, hash, plan, log, watch.Elapsed.TotalSeconds, model);
                Write(Path.Combine(directory, "snapshot.json"), snapshot);
                var result = HandComparison.Compare(item, before, snapshot, Path.GetRelativePath(root, file));
                charts.Add(result);
                Console.WriteLine($"[{Interlocked.Increment(ref done)}/{cases.Length}] {item.Key} {chart.Title} · {result.Status}");
            }
            catch (Exception e)
            {
                var error = $"{item.Key} · {e.GetType().Name} · {e.Message}";
                errors.Add(error);
                Console.Error.WriteLine($"[{Interlocked.Increment(ref done)}/{cases.Length}] {error}");
            }
        });
        var run = new HandRun(Format, suite, root, InputLog.CurrentRuleVersion,
            Fingerprint(typeof(HumanPlanner).Assembly.Location), model.MaxSpeedMillimetersPerSecond,
            model.HandBodyRadiusMillimeters, model.Geometry.JudgementRadiusMillimeters, cases, errors.Order().ToArray());
        var report = new HandReport(run, previous?.CoreSha256, baseline, charts.OrderBy(c => c.Key).ToArray());
        Write(Path.Combine(output, "report.json"), report);
        File.WriteAllText(Path.Combine(output, "report.md"), report.Markdown(output));
        Write(Path.Combine(output, "run.json"), run);
        Console.WriteLine(report.Summary);
        return errors.Count > 0 ? 1 : report.Regressions > 0 ? 2 : 0;
    }

    private static string Fingerprint(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

    private static T Read<T>(string file)
    {
        using var stream = File.OpenRead(file);
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException($"文件为空：{file}");
    }

    private static void Write<T>(string file, T value)
    {
        using var stream = new FileStream(file, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, value, Json);
    }
}
