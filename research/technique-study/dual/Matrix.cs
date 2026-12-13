using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;

internal static class Matrix
{
    // 可选输出目录按样本保存 hands.json，供 ArmProbe 直接递归读取。
    public static void Run(string? output)
    {
        var jobs = from bpm in new[] { 160, 185, 202, 220, 250 }
                   from rotation in Enumerable.Range(0, 8)
                   from pair in Pairs(rotation)
                   select (pair.Name, bpm, rotation, Simai: $"({bpm}){pair.Notes},E");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var rows = jobs.AsParallel().AsOrdered().Select(job =>
        {
            var (name, bpm, rotation, simai) = job;
            var key = $"{name}_{bpm}_{rotation + 1}";
            var chart = SimaiParser.ParseChart(simai, first: 1.003);
            var plan = HumanPlanner.Plan(chart);
            var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
            PlannedStroke? Stroke(ChartNote note) => plan.Strokes.FirstOrDefault(s => s.NoteId == note.Id);
            PlannedStroke? Button(ChartNote slide, double at) => Stroke(chart.Notes.Single(n =>
                n.Kind == NoteKind.Tap && n.StartPosition == slide.StartPosition && Math.Abs(n.Time - at) < 1e-7));
            var heads = slides.Select(s => Button(s, s.Time)).ToArray();
            var taps = slides.Select(s => Button(s, s.SlideStartTime)).ToArray();
            var paths = slides.Select(Stroke).ToArray();
            bool SameHands(PlannedStroke?[] a, PlannedStroke?[] b) =>
                a.Zip(b).All(pair => pair.First != null && pair.First.Hand == pair.Second?.Hand);
            string Hands(PlannedStroke?[] layer) => string.Concat(layer.Select(s => s?.Hand.ToString()[0] ?? '-'));
            var trace = $"{Hands(heads)}->{Hands(taps)}->{Hands(paths)}";
            var sync = paths is [var a and not null, var b and not null] && a.Hand != b.Hand &&
                Math.Abs(a.Start - b.Start) < 1e-7 && Math.Min(a.End, b.End) > Math.Max(a.Start, b.Start);
            var bothCP = slides.All(s => plan.Results.Any(r => r.Note.Id == s.Id && r.Grade == AchievementGrade.Perfect));
            var inward = plan.Diagnostics!.TechniqueUsage.GetValueOrDefault("inward-release") == 2;
            var brush = plan.Diagnostics.TechniqueUsage.GetValueOrDefault("inward-return") == 2;
            if (output != null)
            {
                var dir = Directory.CreateDirectory(Path.Combine(output, key));
                var log = new InputLog { Hands = plan.Tracks };
                File.WriteAllText(Path.Combine(dir.FullName, "hands.json"), JsonSerializer.Serialize(log, options));
            }
            return new { key, bpm, rotation, simai, trace, sync, bothCP, inward, brush, headToTap = SameHands(heads, taps),
                tapToSlide = SameHands(taps, paths), plan.AllCriticalPerfect, motion = plan.Diagnostics!.Movement.SatisfiesMotionConstraints,
                plan.IsSolved };
        }).ToArray();
        var summary = new { total = rows.Length, inward = rows.Count(r => r.inward), brush = rows.Count(r => r.brush), sync = rows.Count(r => r.sync), bothCP = rows.Count(r => r.bothCP),
            headToTap = rows.Count(r => r.headToTap), tapToSlide = rows.Count(r => r.tapToSlide),
            allCP = rows.Count(r => r.AllCriticalPerfect), motion = rows.Count(r => r.motion), solved = rows.Count(r => r.IsSolved) };
        Console.WriteLine(JsonSerializer.Serialize(summary, options));
        if (output != null)
            File.WriteAllText(Path.Combine(output, "matrix.json"), JsonSerializer.Serialize(new { summary, rows }, options));
    }

    private static IEnumerable<(string Name, string Notes)> Pairs(int rotation)
    {
        int K(int button) => (button + rotation - 1) % 8 + 1;
        var sweep = $"{{24}}{K(4)}/{K(5)},{K(3)}/{K(6)},{K(2)}/{K(7)},";
        var mirror = $"{sweep}{{4}}{K(1)}s{K(5)}[8:1]/{K(8)}z{K(4)}[8:1]";
        yield return ("sz", $"{mirror},{K(1)}b/{K(8)}b");
        yield return ("szPlain", $"{mirror},{K(1)}/{K(8)}");
        yield return ("xd", $"{{4}}{K(1)}-{K(5)}[8:1]/{K(8)}-{K(4)}[8:1],{K(1)}b/{K(8)}b");
        foreach (var (name, shape, duration) in new[]
        {
            ("ss", "s", "8:1"), ("zz", "z", "8:1"), ("dd", "-", "8:1"),
            ("ss4", "s", "4:1"), ("zz4", "z", "4:1"), ("dd4", "-", "4:1"), ("dd1", "-", "#1")
        })
            yield return (name, $"{{4}}{K(1)}{shape}{K(5)}[{duration}]/{K(5)}{shape}{K(1)}[{duration}],{K(1)}b/{K(5)}b");
    }
}
