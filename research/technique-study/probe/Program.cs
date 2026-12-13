using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MaiPlay.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["micro", var file]) Matrix(file);
else if (args is ["preparation", var song, var result]) Preparation.Measure(song, result);
else if (args is ["tails", var source, var directory]) SlideTails.Measure(source, directory);
else if (args is ["exchange", var chart, var log, var dest]) Handoff.Compare(chart, log, dest);
else if (args is ["scan", var library, var output, ..]) Scan(library, output, args.Skip(3).ToHashSet());
else throw new ArgumentException("Study micro 输出文件 | scan 曲库 输出文件 [编号-难度 …] | preparation 谱面 求解目录 | tails 谱面 求解目录 | exchange 谱面 轨迹 输出目录");

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

static void Matrix(string file)
{
    List<object> cases = [];
    foreach (double ms in new[] { 31.25, 37.5, 50, 60, 62.5, 64, 75, 100, 125 })
    foreach (var kind in new[] { "ring8", "ring9", "adjacent", "opposite", "jack" })
    foreach (var direction in new[] { -1, 1 })
    foreach (var start in Enumerable.Range(1, 8))
    {
        if (kind is "jack" or "opposite" && direction < 0) continue;
        int Offset(int i) => kind switch { "adjacent" => i % 2, "opposite" => i % 2 * 4, "jack" => 0, _ => i };
        int Key(int i) => (start - 1 + direction * Offset(i) + 8) % 8 + 1;
        var count = kind == "ring8" ? 8 : kind == "ring9" ? 9 : 13;
        var keys = string.Join(',', Enumerable.Range(0, count).Select(Key));
        var chart = SimaiParser.ParseChart($"(120){{#{ms / 1000}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        var strokes = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
        var hands = string.Concat(strokes.Select(s => s.Hand == HandSide.Left ? "L" : "R"));
        var complete = strokes.Select(s => s.NoteId).SequenceEqual(chart.Notes.Select(n => n.Id));
        var alternating = complete && hands.Zip(hands.Skip(1)).All(p => p.First != p.Second);
        var continuous = complete && hands.Distinct().Count() == 1 &&
            strokes.All(s => s.Technique == HandTechnique.Rotation) &&
            plan.Tracks.Single(t => t.Hand == strokes[0].Hand).Frames
                .Where(f => f.Time >= strokes[0].Start - 1e-8 && f.Time <= strokes[^1].Start + 1e-8)
                .All(f => f.Contacts.Any(c => c.Channel == InputChannel.Button));
        var m = plan.Diagnostics!.Movement;
        cases.Add(new { kind, ms, start, direction, plan.IsSolved, complete, hands, alternating, continuous,
            mm = m.TotalDistanceMillimeters, m.PeakSpeedMillimetersPerSecond, m.ProjectedCrossingCount,
            m.DirectionReversalCount, m.SpeedLimitViolations, collisions = m.Collisions.Count });
    }
    File.WriteAllText(file, JsonSerializer.Serialize(new
    {
        core = Hash(typeof(HumanPlanner).Assembly.Location), InputLog.CurrentRuleVersion, cases,
        timing = PairedStrikes()
    }));
}

// 用原判定器比较按节奏交互和逐对合拍。平移整个动作检验时机余量，不改变谱面。
static IEnumerable<object> PairedStrikes()
{
    foreach (var ex in new[] { false, true })
    foreach (double ms in new[] { 31.25, 37.5, 50, 60, 75 })
    foreach (var together in new[] { false, true })
    {
        var token = ex ? "1x,8x" : "1,8";
        var chart = SimaiParser.ParseChart($"(120){{#{ms / 1000}}}{string.Join(',', Enumerable.Repeat(token, 6))},E", first: 1.003);
        var scores = new List<int>();
        for (int tick = -3; tick <= 3; tick++)
        {
            var tracks = chart.Notes.GroupBy(n => n.StartPosition).Select(g =>
            {
                var point = SlidePath.ButtonPosition(g.Key, 1.12);
                var frames = g.SelectMany(n =>
                {
                    var down = (together ? chart.Notes[n.Id / 2 * 2].Time + ms / 2000 : n.Time) +
                        tick * PlaybackSession.LogicStep;
                    return new HandFrame[] { new(down, point, [new("tip", InputChannel.Button, default, .035)]),
                        new(down + .025, point, []) };
                }).ToArray();
                return new HandTrack(g.Key == 1 ? HandSide.Right : HandSide.Left, frames);
            }).ToArray();
            var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(tracks).Events);
            var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
            if (results.Length != chart.Notes.Count) throw new InvalidDataException("回放未结算全部音符。");
            scores.Add(results.Count(e => e.Grade == AchievementGrade.Perfect));
        }
        yield return new { ex, ms, together, scores };
    }
}

static void Scan(string library, string output, HashSet<string> selected)
{
    var cases = new List<object>();
    var counts = new List<(int Difficulty, int Rings, int Trills)>();
    var files = Directory.GetFiles(library, "maidata.txt", SearchOption.AllDirectories);
    foreach (var file in files.Order(StringComparer.Ordinal))
    foreach (var chart in SimaiParser.LoadSong(file).Charts.Where(c => c.Difficulty is 4 or 5 or 6))
    {
        var key = Path.GetFileName(Path.GetDirectoryName(file))!.Split('_')[0] + "-" + chart.Difficulty;
        var windows = Windows(chart).ToArray();
        counts.Add((chart.Difficulty, windows.Count(w => w.Kind == "ring"), windows.Count(w => w.Kind == "adjacent")));
        if (!selected.Contains(key)) continue;
        cases.Add(new { key, chart.Title, chart.Level, chart.Difficulty, chartHash = Hash(file),
            path = Path.GetRelativePath(library, file).Replace('\\', '/'), windows });
    }
    if (selected.Count != cases.Count) throw new InvalidDataException("所选编号与实际谱面数量不符。");
    File.WriteAllText(output, JsonSerializer.Serialize(new
    {
        files = files.Length, cases, scope = counts.GroupBy(c => c.Difficulty).OrderBy(g => g.Key).Select(g =>
            new { difficulty = g.Key, charts = g.Count(), rings = g.Sum(c => c.Rings), adjacent = g.Sum(c => c.Trills),
                withRings = g.Count(c => c.Rings > 0), withAdjacent = g.Count(c => c.Trills > 0) })
    }));
}

// 独立观察外键流，避免把求解器的切段直接当作手法真值。轨道起滑不拆开外键，双押和 Hold 拆开。
static IEnumerable<Window> Windows(Chart chart)
{
    var heads = chart.Notes.Where(n => n.Kind != NoteKind.Slide)
        .GroupBy(n => Math.Round(n.Time, 7)).OrderBy(g => g.Key)
        .Select(g => g.Count() == 1 && g.First().Kind == NoteKind.Tap ? g.First() : null).ToArray();
    foreach (var ring in new[] { true, false })
    {
        int i = 0;
        while (i + 1 < heads.Length)
        {
            if (heads[i] is not { } a || heads[i+1] is not { } b) { i++; continue; }
            var step = (b.StartPosition - a.StartPosition + 8) % 8;
            if (step is not (1 or 7)) { i++; continue; }
            var end = i + 1;
            while (end < heads.Length && heads[end] is { } n &&
                n.Time - heads[end-1]!.Time <= .10000001 &&
                n.StartPosition == (a.StartPosition - 1 + step * (ring ? end - i : (end - i) % 2)) % 8 + 1)
                end++;
            if (end - i < (ring ? 8 : 6)) { i++; continue; }
            var notes = heads[i..end].Select(n => n!).ToArray();
            yield return new(ring ? "ring" : "adjacent", a.Time, notes[^1].Time, notes.Count(n => n.IsEx),
                notes.Select(n => n.Id).ToArray(), notes.Zip(notes.Skip(1)).Max(p => p.Second.Time - p.First.Time) * 1000);
            i = end;
        }
    }
}

internal sealed record Window(string Kind, double Start, double End, int Ex, int[] Ids, double MaxMs);
