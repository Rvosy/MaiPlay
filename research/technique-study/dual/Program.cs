using System.Text.Json;
using MaiPlay.Core;

if (args is ["--matrix", .. var outputArgs])
{
    Matrix.Run(outputArgs.SingleOrDefault());
    return;
}

if (args is ["--cut", var file, var level, var noteId, var directory])
{
    Cut.Compare(file, int.Parse(level), int.Parse(noteId), directory);
    return;
}

var chart = SimaiParser.LoadSong(args[0]).Charts.Single(c => c.Difficulty == int.Parse(args[1]));
// 按解析后的起滑时刻分组。不同星头等待后可能同时起滑，同一星头也可能分时起滑。
var groups = chart.Notes.Where(n => n.Kind == NoteKind.Slide)
    .GroupBy(n => Math.Round(n.SlideStartTime, 7)).Where(g => g.Count() > 1).OrderBy(g => g.Key).ToArray();

PlaybackSession Play(HandReplay replay, HandSide? side)
{
    var events = replay.Events.Where(e => side is null || replay.HandForSource(e.Source) == side);
    var session = new PlaybackSession(chart, PlayMode.Algorithm, events);
    session.Advance(session.FinishTime + PlaybackSession.LogicStep);
    return session;
}

var runs = args.Skip(2).Select(path =>
{
    var replay = InputLog.Load(path).HandReplay ?? throw new InvalidDataException($"{path} 没有手部回放");
    return (Both: Play(replay, null), Left: Play(replay, HandSide.Left), Right: Play(replay, HandSide.Right));
}).ToArray();

var output = groups.Select(group => new
{
    start = group.Key,
    slides = group.Select(n => new
    {
        n.Id, n.Source, n.Time, n.Duration, n.StartPosition, n.EndPosition, n.SlidePath!.IsWifi,
        path = n.StartPosition + string.Concat(n.SlidePath.Segments.Select(s =>
            s.Shape + (s.Via == 0 ? "" : s.Via.ToString()) + s.End)),
        runs = runs.Select(r => new
        {
            grade = r.Both.GetResult(n)!.Grade.ToString(),
            judgedAt = r.Both.GetResult(n)!.Time,
            left = r.Left.GetResult(n)!.Grade.ToString(),
            right = r.Right.GetResult(n)!.Grade.ToString()
        })
    })
});
Console.WriteLine(JsonSerializer.Serialize(new { chart.Title, groups = output }, JsonSerializerOptions.Web));
