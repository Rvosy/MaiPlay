using System.IO.Compression;
using MaiPlay.Core;
using MaiPlay.Skins;
using static MaiPlay.Tests.PlayfieldFrames;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "ReferenceSkins")]
public sealed class ReferenceSkinTests
{
    private static string[] Packages()
    {
        var packages = Directory.GetFiles(TestFiles.Skins, "*.zip");
        Assert.Equal(5, packages.Length);
        return packages;
    }

    [LocalDataFact(LocalData.Skins)]
    public Task UpstreamPacksDecodeAndRenderBothModes() => DesktopApplication.RenderAsync(() =>
    {
        var chart = PreviewChart();
        foreach (var package in Packages())
        {
            using var skin = SkinLibrary.Load(package);
            Frames.SaveText($"gameplay-validation/skins/{skin.Name}-resources.txt",
                string.Join(Environment.NewLine, skin.Warnings.Prepend($"{skin.Assets.Count} PNG decoded")));
            Assert.InRange(skin.Assets.Count, 150, 200);
            Assert.NotNull(skin.Get("WifiSkins/wifi_10.png"));
            Assert.NotNull(skin.Get("SlideOKSkins/miss_wifi_d.png"));

            foreach (var time in new[] { 1.7, 2.3, 3.1, 4.2 })
            {
                byte[] Draw(PlayMode mode) => RenderFrame(chart, skin, time, mode, $"skins/{skin.Name}-{mode}-{time:F1}.png");
                var auto = Draw(PlayMode.AutoPlay);
                var missed = Draw(PlayMode.Algorithm);
                if (time > 2) Assert.False(auto.SequenceEqual(missed));
            }
            CheckTouchHolds(skin);
            CheckReplayFeedback(skin);

            using var extracted = new TemporaryDirectory();
            ZipFile.ExtractToDirectory(package, extracted.Path);
            using var directorySkin = SkinLibrary.Load(extracted.Path);
            Assert.Equal(skin.Assets.Keys.Order(), directorySkin.Assets.Keys.Order());
            foreach (var (name, image) in skin.Assets)
                Assert.Equal(image.PixelSize, directorySkin.Assets[name].PixelSize);
        }
    });

    [LocalDataFact(LocalData.Skins, LocalData.Charts)]
    public Task AcceptanceMastersRenderWithAllFiveSkins() => DesktopApplication.RenderAsync(() =>
    {
        var songs = Directory.GetFiles(TestFiles.Charts, "maidata.txt", SearchOption.AllDirectories)
            .Select(SimaiParser.LoadSong).ToArray();
        Assert.Equal(4, songs.Length);
        var examples = songs.Select(song =>
        {
            var chart = song.Charts.Single(c => c.Difficulty == 5);
            // 同一首歌固定取音符种类较多、长音符交叠的一帧，便于逐包对照。
            var time = chart.Notes.Select(n => n.Time + .08).MaxBy(t =>
            {
                var active = chart.Notes.Where(n => NoteMotion.AppearTime(n, 7.5, 7.5) <= t && n.EndTime > t).ToArray();
                return active.Select(n => n.Kind).Distinct().Count() * 15
                    + active.Sum(n => n.Kind is NoteKind.Slide or NoteKind.Hold or NoteKind.TouchHold ? 3 : 1);
            });
            var name = new DirectoryInfo(song.Directory).Name;
            Frames.SaveText($"gameplay-validation/skins/acceptance/{name}-frame.txt",
                $"{song.Title}\nMaster {chart.Level}\nFrame: {time:F6}s\nNotes: {chart.Notes.Count}");
            return (chart, time, name);
        }).ToArray();

        foreach (var package in Packages())
        {
            using var skin = SkinLibrary.Load(package);
            foreach (var (chart, time, name) in examples)
                RenderFrame(chart, skin, time, PlayMode.AutoPlay,
                    $"skins/acceptance/{name}-{skin.Name}.png", readPixels: false);
        }
    });

    private static Chart PreviewChart()
    {
        var notes = new List<ChartNote>
        {
            new() { Kind = NoteKind.Tap, Time = 2, StartPosition = 1, IsEx = true },
            new() { Kind = NoteKind.Tap, Time = 2, StartPosition = 8, IsEach = true },
            new() { Kind = NoteKind.Hold, Time = 2, Duration = 2, StartPosition = 3, IsBreak = true, IsEx = true },
            new() { Kind = NoteKind.Hold, Time = 2.4, Duration = 1, StartPosition = 7, IsEach = true },
            new() { Kind = NoteKind.Touch, Time = 2.7, TouchArea = "B2", StartPosition = 2 },
            new() { Kind = NoteKind.Touch, Time = 3, TouchArea = "B2", StartPosition = 2, IsEach = true },
            new() { Kind = NoteKind.Touch, Time = 3.4, TouchArea = "B2", StartPosition = 2, IsBreak = true },
            new() { Kind = NoteKind.TouchHold, Time = 2, Duration = 2, TouchArea = "C" },
            new() { Kind = NoteKind.Tap, Time = 2.1, StartPosition = 5, IsStar = true, IsDoubleStar = true, IsEx = true },
            new() { Kind = NoteKind.Slide, Time = 2.1, SlideStartTime = 2.6, Duration = 1.3, StartPosition = 5, EndPosition = 1,
                Source = "5w1[4:1]", SlidePath = new SlidePath([new("w", 5, 1)], [1.3]) },
            new() { Kind = NoteKind.Slide, Time = 2.1, SlideStartTime = 2.6, Duration = 1.3, StartPosition = 5, EndPosition = 8,
                IsEach = true, Source = "5^8[4:1]", SlidePath = new SlidePath([new("^", 5, 8)], [1.3]) }
        };
        notes = notes.OrderBy(n => n.Time).Select((n, index) => n with { Id = index }).ToList();
        return new Chart("Skin preview", "", "", 5, "", notes, 5);
    }
}
