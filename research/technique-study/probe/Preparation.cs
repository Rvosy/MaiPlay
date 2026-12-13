using System.Text.Json;
using MaiPlay.Core;

internal static class Preparation
{
    // 仅使用已保存的手部输入。两段之间是否真正离屏、夹音分工、末区完成时刻分别测量。
    internal static void Measure(string source, string directory)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "results.json")));
        var data = doc.RootElement;
        var chart = SimaiParser.LoadSong(source).Charts.Single(c => c.Difficulty == data.GetProperty("difficulty").GetInt32());
        var replay = InputLog.Load(Path.Combine(directory, "hands.json")).HandReplay!;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var strokes = data.GetProperty("strokes").EnumerateArray().Select(s => new
        {
            id = s.GetProperty("noteId").GetInt32(),
            hand = Enum.Parse<HandSide>(s.GetProperty("hand").GetString()!),
            start = s.GetProperty("start").GetDouble(), end = s.GetProperty("end").GetDouble()
        }).OrderBy(s => s.start).ToArray();
        var slides = chart.Notes.Where(n => n.Kind == NoteKind.Slide).ToArray();
        var observations = new List<object>();
        foreach (var n in slides.Where(n => n.Duration >= 1.5 && n.SlidePath is { IsWifi: false })
            .OrderBy(n => n.SlideStartTime + n.Duration / 2))
        {
            var mid = n.SlideStartTime + n.Duration / 2;
            session.Advance(mid);
            var path = n.SlidePath!;
            var arc = path.Segments is [{ Shape: "<" or ">" or "^" }];
            var steps = (n.EndPosition - n.StartPosition + 8) % 8;
            var clockwise = path.Segments[0].Shape == "^" ? steps < 4 :
                (n.StartPosition is 1 or 2 or 7 or 8) == (path.Segments[0].Shape == ">");
            var isolatedArc = arc && n.Duration >= 2 - 1e-7 && (steps == 0 || (clockwise ? steps : 8 - steps) >= 3) &&
                !slides.Any(m => m != n && m.SlideStartTime < n.EndTime - 1e-7 && n.SlideStartTime < m.EndTime - 1e-7);
            observations.Add(new
            {
                n.Id, isolatedArc, progress = session.GetSlideProgress(n),
                remaining = session.SlideTrace.LastOrDefault(t => t.NoteId == n.Id && t.Branch == 0)?.RemainingAreas
            });
        }
        session.Advance(session.FinishTime + .1);
        if (data.GetProperty("results").EnumerateArray().Any(x => session.GetResult(chart.Notes[x.GetProperty("id").GetInt32()])
            ?.Grade.ToString() != x.GetProperty("grade").GetString())) throw new InvalidDataException(directory);
        var splits = new List<object>();
        foreach (var g in strokes.GroupBy(s => s.id))
        {
            var first = g.First();
            var last = g.Last();
            if (g.Count() != 2 || last.start - first.end <= 2 * PlaybackSession.LogicStep ||
                chart.Notes[g.Key].Kind != NoteKind.Slide) continue;
            var release = first.end + 2 * PlaybackSession.LogicStep;
            var trace = session.SlideTrace.Where(t => t.NoteId == g.Key && t.Branch == 0).ToArray();
            var done = trace.FirstOrDefault(t => t.RemainingAreas == 0)?.Time;
            splits.Add(new
            {
                id = g.Key, hand = first.hand.ToString(), tailHand = last.hand.ToString(), first.start,
                free = first.end, resume = last.start, end = last.end,
                released = replay.PoseAt(first.hand, release)?.Contacts.Count == 0,
                remaining = trace.LastOrDefault(t => t.Time <= release)?.RemainingAreas,
                beforeTail = trace.LastOrDefault(t => t.Time < last.start)?.RemainingAreas,
                finishedDuringTail = done >= last.start && done <= last.end + PlaybackSession.LogicStep,
                reused = strokes.Where(s => s.hand == first.hand && s.start >= first.end && s.end <= last.start &&
                    s.id != g.Key && replay.PoseAt(s.hand, (s.start + s.end) / 2)?.Contacts.Count > 0).Select(s => s.id)
            });
        }
        int moves = 0, waited = 0;
        foreach (var side in replay.Hands)
        {
            var frames = replay.TrackFor(side)!.Frames;
            for (int i = 1; i < frames.Count; i++)
            {
                if (frames[i].Contacts.Count > 0 || frames[i - 1].Contacts.Count == 0) continue;
                var next = i + 1;
                while (next < frames.Count && frames[next].Contacts.Count == 0) next++;
                if (next == frames.Count || frames[next].Time - frames[i].Time < .2 ||
                    frames[next].Position.DistanceTo(frames[i].Position) <= 1e-5) continue;
                moves++;
                if (replay.PoseAt(side, frames[i].Time + .1)!.Position.DistanceTo(frames[i].Position) <= 1e-5) waited++;
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { moves, waited, observations, splits }));
    }
}
