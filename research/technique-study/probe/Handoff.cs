using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;

// 系ぎて EXP 开头两条相向长弧的反事实实验。只变换这一对接触，后续谱面原样回放。
internal static class Handoff
{
    public static void Compare(string file, string log, string output)
    {
        var chart = SimaiParser.LoadSong(file).Charts.Single(c => c.Difficulty == 4);
        var source = InputLog.Load(log);
        var model = new HumanMotionModel();
        var left = source.Hands.Single(t => t.Hand == HandSide.Left);
        var right = source.Hands.Single(t => t.Hand == HandSide.Right);
        ChartPoint At(HandTrack track, double t) => HumanMotionModel.PositionAt(track.Frames, t);
        var first = chart.Notes.Where(n => n.Kind == NoteKind.Slide).OrderBy(n => n.SlideStartTime).Take(2).ToArray();
        var begin = first.Max(n => n.SlideStartTime);
        var end = first.Min(n => n.EndTime);
        const int hz = PlaybackSession.LogicHz;
        var cross = Enumerable.Range((int)Math.Ceiling(begin * hz), (int)((end - begin) * hz))
            .Select(i => i / (double)hz).First(t => At(left, t).X > At(right, t).X);
        var data = new List<object>();
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        foreach (int gapMs in new[] { 0, 50, 100, 200, 300, 400, 600, 800, 1200, 1600, 2000 })
        {
            var from = cross - gapMs / 2000d;
            var to = cross + gapMs / 2000d;
            var tracks = gapMs == 0 ? source.Hands : new[] { Exchange(left, right, -1), Exchange(right, left, 1) };
            var replay = new HandReplay(tracks);
            var motion = model.Analyze(tracks);
            var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
            var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
            var path = Directory.CreateDirectory(Path.Combine(output, gapMs.ToString())).FullName;
            File.WriteAllText(Path.Combine(path, "hands.json"), JsonSerializer.Serialize(new InputLog { Hands = tracks }, options));
            data.Add(new { gapMs, from, to, notes = chart.Notes.Count, finals = results.Length,
                criticalPerfectCount = results.Count(e => e.Grade == AchievementGrade.Perfect), session.DXScore,
                failed = results.Where(e => e.Grade != AchievementGrade.Perfect).Select(e => new { e.Note.Id, e.Grade }),
                motion.SpeedLimitViolations, collisions = motion.Collisions.Count, motion.TotalDistanceMillimeters,
                motion.ProjectedCrossingSeconds, peakDuringExchange = tracks.Max(track => track.Frames.Zip(track.Frames.Skip(1))
                    .Where(p => p.First.Time < to && p.Second.Time > from)
                    .Select(p => model.Geometry.DistanceMillimeters(p.First.Position, p.Second.Position) /
                        (p.Second.Time - p.First.Time)).DefaultIfEmpty().Max()) });

            HandTrack Exchange(HandTrack own, HandTrack other, int side)
            {
                var a = At(own, from);
                var b = At(other, to);
                var frames = own.Frames.TakeWhile(f => f.Time < from).ToList();
                var pose = source.HandReplay!.PoseAt(other.Hand, to)!;
                if (frames[^1].Contacts.Count == 0 || pose.Contacts.Count == 0)
                    throw new InvalidDataException("交接点应落在双轨接触期间。");
                // 离屏时两手分别从左、右绕行，在对侧轨道当前手位重新触屏。
                var mid = new ChartPoint(side * .55, (a.Y + b.Y) / 2);
                int count = (int)Math.Ceiling((to - from) * PlaybackSession.LogicHz);
                for (int i = 0; i < count; i++)
                {
                    var t = i / (double)count;
                    var xy = ChartPoint.Lerp(ChartPoint.Lerp(a, mid, t), ChartPoint.Lerp(mid, b, t), t);
                    frames.Add(new(from + (to - from) * t, xy, []));
                }
                frames.Add(new(to, b, pose.Contacts));
                foreach (var frame in other.Frames.Where(f => f.Time > to))
                {
                    frames.Add(frame);
                    if (frame.Contacts.Count == 0) break;
                }
                // 轨尾释放后在新出口等待，到下一次原定进场时刻再接回自己的手序。
                int next = own.Frames.ToList().FindIndex(f => f.Time > to && f.Contacts.Count == 0) + 1;
                var departure = own.Frames[next];
                if (departure.Contacts.Count != 0 || departure.Time <= frames[^1].Time)
                    throw new InvalidDataException("两条轨道结束后需有共同的空闲区间。");
                frames.Add(departure with { Position = frames[^1].Position });
                frames.AddRange(own.Frames.Skip(next + 1));
                return new(own.Hand, frames);
            }
        }
        File.WriteAllText(Path.Combine(output, "timing.json"), JsonSerializer.Serialize(data, options));
    }
}
