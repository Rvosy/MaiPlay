using MaiPlay.Core;

namespace MaiPlay.Tests;

[Trait("Category", "ReferenceCharts")]
public sealed class CoreAcceptanceTests
{
    [LocalDataFact(LocalData.Charts)]
    public void ReferenceChartsMatchExpectedCountsAndSettleInBothModes()
    {
        var expected = new Dictionary<string, int[]>
        {
            ["11160"] = [221, 375, 647, 991], ["11377"] = [207, 406, 673, 946],
            ["226"] = [208, 485, 495, 608, 787], ["239"] = [142, 249, 507, 777, 753]
        };
        foreach (var (id, counts) in expected)
        {
            var path = Path.Combine(TestFiles.Charts, id, "maidata.txt");
            Assert.True(File.Exists(path), $"缺少验收谱面 {path}。");
            var song = SimaiParser.LoadSong(path);
            Assert.Equal(counts, song.Charts.Select(c => c.Notes.Count));
            foreach (var chart in song.Charts)
            {
                Assert.All(chart.Notes.Where(n => n.Kind == NoteKind.Slide), n =>
                    Assert.True(double.IsFinite(n.SlidePath!.Length) && n.Duration > 0));
                foreach (var mode in Enum.GetValues<PlayMode>())
                {
                    var session = new PlaybackSession(chart, mode);
                    var maximum = session.Achievement.Percentage;
                    for (var tick = 0; tick < (chart.Duration + 2) * 73; tick++)
                        session.Advance(tick / 73.0);
                    Assert.Equal(0, session.Remaining);
                    Assert.Equal(chart.Notes.Count, mode == PlayMode.AutoPlay ? session.Completed : session.Missed);
                    Assert.Equal(0, mode == PlayMode.AutoPlay ? session.Missed : session.Completed);
                    var score = session.Achievement;
                    Assert.Equal(mode == PlayMode.AutoPlay ? maximum : 0m, score.Percentage);
                    if (mode == PlayMode.Algorithm)
                    {
                        Assert.Equal(score.TotalBaseScore, score.LostBaseScore);
                        Assert.Equal(score.TotalExtraScore, score.LostExtraScore);
                    }
                }
            }
        }
    }
}
