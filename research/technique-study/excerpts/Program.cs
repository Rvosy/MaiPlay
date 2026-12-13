using System.Security.Cryptography;
using System.Text.Json;
using MaiPlay.Core;

if (args is not [var library, var output])
    throw new ArgumentException("Excerpts 曲库目录 输出文件.json");

var files = Directory.GetFiles(library, "maidata.txt", SearchOption.AllDirectories);
var chartCount = 0;
var results = new List<Result>();
var exceptions = new List<object>();
var selection = new List<object>();
foreach (var file in files.Order(StringComparer.Ordinal))
{
    var path = Path.GetRelativePath(library, file).Replace('\\', '/');
    string? chartHash = null;
    foreach (var chart in SimaiParser.LoadSong(file).Charts.Where(c => c.Difficulty >= 4))
    {
        chartCount++;
        foreach (var (kind, notes) in SelectExcerpts(chart))
        {
            var sample = new
            {
                path, chartHash = chartHash ??= Hash(file), chart.Title, chart.Difficulty, chart.Level, kind,
                start = notes[0].Time, end = notes[^1].Time, ids = notes.Select(n => n.Id).ToArray(),
                intervalMs = (notes[^1].Time - notes[0].Time) * 1000 / (notes.Length - 1),
                firstKey = notes[0].StartPosition, secondKey = notes[1].StartPosition,
                ex = notes.Count(n => n.IsEx), breaks = notes.Count(n => n.IsBreak), stars = notes.Count(n => n.IsStar)
            };
            selection.Add(sample);
            var (result, hands) = Evaluate(chart, kind, notes);
            results.Add(result);
            if (!result.Solved || !result.Stable) exceptions.Add(new { sample, hands, result });
        }
    }
}

var summary = results.GroupBy(r => r.Kind).OrderBy(g => g.Key).Select(g => new
{
    kind = g.Key, samples = g.Count(), solved = g.Count(r => r.Solved), stable = g.Count(r => r.Stable),
    solvedAndStable = g.Count(r => r.Solved && r.Stable), crossings = g.Sum(r => r.Crossings),
    reversals = g.Sum(r => r.Reversals)
}).ToArray();
var report = new
{
    core = Hash(typeof(HumanPlanner).Assembly.Location), InputLog.CurrentRuleVersion,
    files = files.Length, charts = chartCount, samples = results.Count, solved = results.Count(r => r.Solved),
    selectionHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(selection))),
    summary, exceptions
};
var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
File.WriteAllText(output, JsonSerializer.Serialize(report, options));
Console.WriteLine(JsonSerializer.Serialize(summary, options));

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

// 直接观察需求时间序列，避免求解器自身的配置分段决定入选样本。
static IEnumerable<(string Kind, ChartNote[] Notes)> SelectExcerpts(Chart chart)
{
    const double epsilon = .00001;
    var demands = GameplayDemandCompiler.Compile(chart);
    int Key(int i) => demands[i].Note.StartPosition;
    double Gap(int i) => demands[i].Start - demands[i - 1].Start;
    int Step(int i) => (Key(i) - Key(i - 1) + 12) % 8 - 4;
    for (var start = 0; start + 5 < demands.Count; start++)
    {
        if (demands[start].Note.Kind != NoteKind.Tap || start > 0 && Gap(start) < epsilon) continue;
        // 同刻输入、非 Tap 或长间隔会截断这一串单击。
        var end = start + 1;
        while (end < demands.Count && demands[end].Note.Kind == NoteKind.Tap &&
               Gap(end) is > epsilon and < .101 && (end + 1 == demands.Count || Gap(end + 1) > epsilon)) end++;
        if (end - start < 6) continue;

        var ring = start + 2;
        while (ring < end && Math.Abs(Step(start + 1)) == 1 && Step(ring) == Step(start + 1)) ring++;
        var trill = start + 2;
        while (trill < end && Key(start) != Key(start + 1) && Key(trill) == Key(trill - 2)) trill++;
        if (ring - start >= 8) end = ring;
        else if (trill - start >= 6) end = trill;
        else
        {
            // 先跳过两列各自沿邻键移动的交互流，防止把其内部固定两键的子串另算一次。
            var moving = start + 2;
            while (moving < end && Math.Abs(Step(moving)) >= 2 && Math.Abs(Step(moving - 1)) >= 2 &&
                   Math.Abs((Key(moving) - Key(moving - 2) + 12) % 8 - 4) <= 1) moving++;
            if (moving - start >= 8) start = moving - 2;
            continue;
        }

        var intervals = Enumerable.Range(start + 1, end - start - 1).Select(Gap).ToArray();
        var target = end == ring ? end - start == 9 : intervals.Average() < .0625 - 1e-8;
        if (target && intervals.Max() - intervals.Min() < .001 &&
            !demands.Take(start).Any(d => d.End > demands[start].Start))
        {
            var kind = end == ring ? "ring" : Math.Abs(Step(start + 1)) == 1 ? "adjacent" : "distant";
            yield return (kind, demands.Skip(start).Take(end - start).Select(d => d.Note).ToArray());
        }
        // 末键也可作为下一段的首键。
        start = end - 2;
    }
}

static (Result Result, string Hands) Evaluate(Chart source, string kind, ChartNote[] original)
{
    // 保留 EX、星头等属性及采样相位，移除片段前后的任务。片段成绩只反映独立求解。
    var offset = Math.Floor(original[0].Time) - 1;
    var notes = original.Select((n, i) => n with
    {
        Id = i, Time = n.Time - offset, SlideStartTime = n.SlideStartTime - offset
    }).ToArray();
    var plan = HumanPlanner.Plan(source with { Notes = notes, Duration = notes[^1].EndTime + .3 });
    var strokes = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
    var complete = strokes.Select(s => s.NoteId).SequenceEqual(notes.Select(n => n.Id));
    var hands = string.Concat(strokes.Select(s => s.Hand == HandSide.Left ? "L" : "R"));
    var stable = complete && (kind == "ring"
        ? strokes.All(s => s.Hand == strokes[0].Hand && s.Technique == HandTechnique.Rotation) &&
          plan.Tracks.Single(t => t.Hand == strokes[0].Hand).Frames
              .Where(f => f.Time >= strokes[0].Start - 1e-8 && f.Time <= strokes[^1].Start + 1e-8)
              .All(f => f.Contacts.Any(c => c.Channel == InputChannel.Button))
        : hands.Zip(hands.Skip(1)).All(p => p.First != p.Second));
    var motion = plan.Diagnostics!.Movement;
    return (new(kind, plan.IsSolved, stable, motion.ProjectedCrossingCount, motion.DirectionReversalCount), hands);
}

internal sealed record Result(string Kind, bool Solved, bool Stable, int Crossings, int Reversals);
