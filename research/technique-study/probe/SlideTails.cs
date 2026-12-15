using System.Text.Json;
using MaiPlay.Core;

internal static class SlideTails
{
    // 以独立起滑、没有接力且只有一条动作的普通星为样本。仅凭 Critical Perfect 无法判断手有没有划到星尾。
    public static void Measure(string source, string directory)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "results.json")));
        var data = doc.RootElement;
        var chart = SimaiParser.LoadSong(source).Charts.Single(c => c.Difficulty == data.GetProperty("difficulty").GetInt32());
        var replay = InputLog.Load(Path.Combine(directory, "hands.json")).HandReplay!;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToDictionary(e => e.Note.Id);
        if (results.Count != chart.Notes.Count || data.GetProperty("results").EnumerateArray().Any(x =>
            results[x.GetProperty("id").GetInt32()].Grade.ToString() != x.GetProperty("grade").GetString()))
            throw new InvalidDataException($"逐音回放不一致 {directory}");
        var strokes = data.GetProperty("strokes").EnumerateArray().ToLookup(s => s.GetProperty("noteId").GetInt32());
        var links = SlideConnections.Analyze(chart).SelectMany(c => new[] { c.PreviousId, c.NextId }).ToHashSet();
        var measured = new SortedDictionary<int, double>();
        foreach (var group in chart.Notes.Where(n => n.Kind == NoteKind.Slide).GroupBy(n => Math.Round(n.SlideStartTime, 7)))
        {
            if (group.Count() != 1) continue;
            var n = group.Single();
            if (n.SlidePath!.IsWifi || links.Contains(n.Id) || strokes[n.Id].Count() != 1 ||
                results[n.Id].Grade != AchievementGrade.Perfect) continue;
            var s = strokes[n.Id].Single();
            var hand = Enum.Parse<HandSide>(s.GetProperty("hand").GetString()!);
            var at = s.GetProperty("end").GetDouble();
            var p = HumanMotionModel.PositionAt(replay.TrackFor(hand)!.Frames, at);
            measured[n.Id] = Math.Round(p.DistanceTo(n.SlidePath.PointAt(1)), 6);
        }
        Console.WriteLine(JsonSerializer.Serialize(measured));
    }
}
