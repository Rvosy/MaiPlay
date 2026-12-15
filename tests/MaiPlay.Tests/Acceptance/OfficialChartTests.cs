using System.Collections.Concurrent;
using System.Text.Json;
using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class OfficialChartTests
{
    [LocalDataFact(LocalData.OfficialLibrary)]
    [Trait("Category", "OfficialLibrary")]
    public void ConvertedOfficialLibraryLoadsAudioAndSettlesEveryNoteInBothModes()
    {
        var root = Path.GetFullPath(TestFiles.OfficialLibrary!);
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "report.json")));
        var entries = manifest.RootElement.GetProperty("songs").EnumerateArray().ToArray();
        Assert.NotEmpty(entries);
        var failures = new ConcurrentBag<string>();
        var songs = 0; var charts = 0; var notes = 0;
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) }, entry =>
        {
            var relative = entry.GetProperty("directory").GetString()!;
            try
            {
                var song = SimaiParser.LoadSong(Path.Combine(root, relative));
                Assert.NotNull(song.AudioPath);
                Assert.True(new FileInfo(song.AudioPath).Length > 0);
                Assert.Equal(entry.GetProperty("charts").GetArrayLength(), song.Charts.Count);
                foreach (var chart in song.Charts)
                {
                    var expected = entry.GetProperty("charts").EnumerateArray()
                        .Single(c => c.GetProperty("difficulty").GetInt32() == chart.Difficulty).GetProperty("stats");
                    Assert.Equal(expected.GetProperty("count").GetInt32(), chart.Notes.Count);
                    foreach (var mode in Enum.GetValues<PlayMode>())
                    {
                        var session = new PlaybackSession(chart, mode);
                        session.Advance(session.FinishTime + .1);
                        Assert.Equal(0, session.Remaining);
                        Assert.Equal(chart.Notes.Count, mode == PlayMode.AutoPlay ? session.Completed : session.Missed);
                        Assert.All(chart.Notes, n => Assert.NotNull(session.GetResult(n)));
                    }
                    Interlocked.Increment(ref charts);
                    Interlocked.Add(ref notes, chart.Notes.Count);
                }
                Interlocked.Increment(ref songs);
            }
            catch (Exception e) { failures.Add(relative + ": " + e.Message); }
        });
        var output = JsonSerializer.Serialize(new { songs, charts, notes, failures = failures.Order().ToArray() },
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(root, "playback-validation.json"), output);
        Assert.True(failures.IsEmpty, string.Join(Environment.NewLine, failures.Order()));
    }
}
