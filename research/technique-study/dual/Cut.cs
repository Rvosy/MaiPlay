using System.Text.Json;
using MaiPlay.Core;

internal static class Cut
{
    // 用输入日志重放指定同起双轨。只改接触的结束时刻，保留其他音符、轨迹位置和判定器。
    public static void Compare(string chartPath, int difficulty, int noteId, string directory)
    {
        var chart = SimaiParser.LoadSong(chartPath).Charts.Single(c => c.Difficulty == difficulty);
        var time = chart.Notes.Single(n => n.Id == noteId && n.Kind == NoteKind.Slide).SlideStartTime;
        var pair = chart.Notes.Where(n => n.Kind == NoteKind.Slide && Math.Abs(n.SlideStartTime - time) < 1e-7).ToArray();
        if (pair.Length != 2) throw new InvalidDataException("需要一对同起滑轨");
        var replay = InputLog.Load(Path.Combine(directory, "hands.json")).HandReplay!;
        using var report = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "results.json")));
        var motions = report.RootElement.GetProperty("strokes").EnumerateArray()
            .Where(s => pair.Any(n => n.Id == s.GetProperty("noteId").GetInt32()))
            .ToDictionary(s => Enum.Parse<HandSide>(s.GetProperty("hand").GetString()!),
                s => (Start: s.GetProperty("start").GetDouble(), End: s.GetProperty("end").GetDouble()));
        if (motions.Count != 2) throw new InvalidDataException("需要左右手各有一段独立划动");
        // 对向直径上取最靠近圆心的关键帧，分别验证“完整输入”和“内戳后立刻松手”。
        var turns = motions.ToDictionary(kv => kv.Key, kv => replay.TrackFor(kv.Key)!.Frames
            .Where(f => f.Time >= kv.Value.Start && f.Time <= kv.Value.End)
            .MinBy(f => f.Position.DistanceTo(default))!.Time);
        foreach (var cutAtTurn in new[] { false, true })
        {
            var tracks = motions.Select(entry =>
            {
                var end = entry.Value.End;
                var cut = turns[entry.Key];
                var hand = entry.Key;
                var frames = replay.TrackFor(hand)!.Frames;
                if (!cutAtTurn) return new HandTrack(hand, frames);
                var before = frames.Where(f => f.Time < cut - 1e-8);
                var after = frames.Where(f => f.Time > cut + 1e-8)
                    .Select(f => f.Time < end ? f with { Contacts = [] } : f);
                return new HandTrack(hand, [.. before, new(cut, replay.PoseAt(hand, cut)!.Position, []), .. after]);
            }).ToArray();
            var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(tracks).Events);
            session.Advance(session.FinishTime + PlaybackSession.LogicStep);
            var results = pair.Select(n => new
            {
                n.Id, grade = session.GetResult(n)!.Grade.ToString(), at = session.GetResult(n)!.Time,
                steps = session.SlideTrace.Where(t => t.NoteId == n.Id && t.Branch >= 0)
                    .Select(t => new { t.Time, left = t.RemainingAreas })
            });
            Console.WriteLine(JsonSerializer.Serialize(new { chart.Title, time, turns, cutAtTurn, results }));
        }
    }
}
