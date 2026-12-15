using System.IO.Compression;
using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay.Tests;

[CollectionDefinition("Skin rendering", DisableParallelization = true)]
public sealed class SkinRenderingCollection;

[Collection("Skin rendering")]
public sealed class SkinTests
{
    private static readonly Lazy<bool> AvaloniaReady = new(() =>
    {
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia().SetupWithoutStarting();
        return true;
    });

    [Fact]
    public void ReplayTimelineSeparatesLiftedStrikesAndMergesContinuousSweeps()
    {
        HandContact[] contact = [new("finger", InputChannel.Button, default, .04)];
        var replay = new HandReplay([new(HandSide.Right, [
            new(0, default, []), new(1, new(0, 1), contact), new(1.1, new(1, 0), contact),
            new(1.2, new(1, 0), []), new(2, new(0, 1), contact), new(2.1, new(0, 1), [])])]);
        Assert.Equal([(HandSide.Right, 1d, 1.2), (HandSide.Right, 2d, 2.1)], SeekTimeline.ContactSpans(replay));
    }

    [Fact]
    public void TimelineDragSeeksOnReleaseAndZoomKeepsTargetVisible()
    {
        _ = AvaloniaReady.Value;
        var timeline = new SeekTimeline { Height = 46 };
        var window = new Window { Content = timeline, Width = 600, Height = 46 };
        var targets = new List<double>();
        var started = 0;
        timeline.ScrubStarted += () => started++;
        timeline.SeekRequested += targets.Add;
        window.Show();
        try
        {
            timeline.SetRange(-2, 120);
            timeline.SetTime(60);
            window.MouseDown(new Point(150, 18), MouseButton.Left);
            window.MouseMove(new Point(300, 18));
            Assert.Equal(1, started);
            Assert.Empty(targets);
            window.MouseUp(new Point(300, 18), MouseButton.Left);
            Assert.InRange(Assert.Single(targets), 58, 62);
            timeline.Zoom(.5);
            Assert.InRange(60, timeline.ViewStart, timeline.ViewEnd);
            Assert.Equal(61, timeline.ViewEnd - timeline.ViewStart, 5);
            window.MouseDown(new Point(300, 18), MouseButton.Right);
            window.MouseMove(new Point(400, 18));
            window.MouseUp(new Point(400, 18), MouseButton.Right);
            Assert.Single(targets);
            Assert.True(timeline.ViewStart < 20);
            timeline.Fit();
            Assert.Equal(-2, timeline.ViewStart);
            Assert.Equal(120, timeline.ViewEnd);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void UnsafeZipPathsAreRejectedWithoutWritingFiles()
    {
        _ = AvaloniaReady.Value;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("../escape.png");
            Assert.Throws<InvalidDataException>(() => SkinLibrary.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingHoldOnFallsBackButMissingVariantsDoNot()
    {
        _ = AvaloniaReady.Value;
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(Path.Combine(root, "TapSkins"));
        Directory.CreateDirectory(Path.Combine(root, "HoldSkins"));
        try
        {
            using var image = new RenderTargetBitmap(new PixelSize(2, 2));
            image.Save(Path.Combine(root, "TapSkins/tap.png"));
            image.Save(Path.Combine(root, "HoldSkins/hold.png"));
            using var skin = SkinLibrary.Load(root);
            Assert.Same(skin.Get("HoldSkins/hold.png"), skin.Get("HoldSkins/hold_on.png"));
            Assert.Null(skin.Get("TapSkins/tap_each.png"));
            Assert.Null(skin.Get("HoldSkins/hold_each_on.png"));
            Assert.Null(skin.Get("TouchSkins/touch_break.png"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void BreakOverridesEachWhileExRemainsAnOverlay()
    {
        var note = new ChartNote { IsEach = true, IsBreak = true, IsEx = true, IsStar = true, IsDoubleStar = true };
        Assert.Equal("StarSkins/star_break_double.png", SkinSprites.Tap(note));
        Assert.Equal("StarSkins/star_ex_double.png", SkinSprites.Ex(note));
        Assert.Equal("HoldSkins/hold_break_on.png", SkinSprites.Hold(note, true, false));
        Assert.Equal("HoldSkins/hold_off.png", SkinSprites.Hold(note, true, true));
        Assert.Equal("TouchSkins/touch_break_point.png", SkinSprites.TouchPoint(note));
    }

    [Fact]
    public void CorruptPngNamesTheResourceInError()
    {
        _ = AvaloniaReady.Value;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("TapSkins/tap.png").Open())) writer.Write("not a png");
            Assert.Contains("TapSkins/tap.png", Assert.Throws<InvalidDataException>(() => SkinLibrary.Load(path)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void HugePngHeaderIsRejectedBeforeImageDecode()
    {
        _ = AvaloniaReady.Value;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            var header = new byte[24];
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(header, 0);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16, 4), 1_000_000);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), 1_000_000);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var output = zip.CreateEntry("TapSkins/tap.png").Open()) output.Write(header);
            var error = Assert.Throws<InvalidDataException>(() => SkinLibrary.Load(path));
            Assert.Contains("尺寸过大", error.Message);
            Assert.Contains("TapSkins/tap.png", error.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    [Trait("Category", "ReferenceSkins")]
    public void AvailableUpstreamPacksDecodeAndRenderBothModes()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var reference = Path.Combine(root, ".reference", "MajdataPlay-Skins");
        // The licensed reference artwork is intentionally not shipped with MaiPlay.
        // Clone the documented upstream repository to opt into this integration check.
        if (!Directory.Exists(reference)) return;
        var packages = Directory.GetFiles(reference, "*.zip");
        Assert.Equal(5, packages.Length);
        var output = Path.Combine(root, "artifacts", "gameplay-validation", "skins");
        Directory.CreateDirectory(output);
        var chart = PreviewChart();
        foreach (var package in packages)
        {
            using var skin = SkinLibrary.Load(package);
            File.WriteAllLines(Path.Combine(output, $"{skin.Name}-resources.txt"),
                new[] { $"{skin.Assets.Count} PNG decoded" }.Concat(skin.Warnings));
            Assert.InRange(skin.Assets.Count, 150, 200);
            Assert.NotNull(skin.Get("WifiSkins/wifi_10.png"));
            Assert.NotNull(skin.Get("SlideOKSkins/miss_wifi_d.png"));
            foreach (var mode in Enum.GetValues<PlayMode>())
            foreach (var time in new[] { 1.7, 2.3, 3.1, 4.2 })
            {
                RenderFrame(chart, skin, time, mode, Path.Combine(output, $"{skin.Name}-{mode}-{time:F1}.png"));
            }
            // The extracted-directory path must preserve exactly the same images.
            var extracted = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            try
            {
                ZipFile.ExtractToDirectory(package, extracted);
                using var directorySkin = SkinLibrary.Load(extracted);
                Assert.Equal(skin.Assets.Keys.Order().ToArray(), directorySkin.Assets.Keys.Order().ToArray());
                Assert.Equal(skin.Get("TapSkins/tap.png")!.PixelSize, directorySkin.Get("TapSkins/tap.png")!.PixelSize);
            }
            finally { Directory.Delete(extracted, true); }
        }
    }

    [Fact]
    [Trait("Category", "ReferenceSkins")]
    public void AvailableAcceptanceMastersRenderWithAllFiveSkins()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var acceptance = Path.Combine(root, ".reference", "acceptance");
        var skins = Path.Combine(root, ".reference", "MajdataPlay-Skins");
        if (!Directory.Exists(acceptance) || !Directory.Exists(skins)) return;
        var songs = Directory.GetFiles(acceptance, "maidata.txt", SearchOption.AllDirectories)
            .Select(SimaiParser.LoadSong).ToArray();
        Assert.Equal(4, songs.Length);
        var output = Path.Combine(root, "artifacts", "gameplay-validation", "skins", "acceptance");
        Directory.CreateDirectory(output);
        foreach (var package in Directory.GetFiles(skins, "*.zip"))
        {
            using var skin = SkinLibrary.Load(package);
            foreach (var song in songs)
            {
                var chart = song.Charts.Single(c => c.Difficulty == 5);
                // Pick an actual busy passage, weighted toward simultaneous long-note
                // families, instead of a fixed frame that might show only empty space.
                var time = chart.Notes.Select(n => n.Time + .08).OrderByDescending(t =>
                {
                    var active = chart.Notes.Where(n => NoteMotion.AppearTime(n, 7.5, 7.5) <= t && n.EndTime > t).ToArray();
                    return active.Select(n => n.Kind).Distinct().Count() * 15
                        + active.Sum(n => n.Kind is NoteKind.Slide or NoteKind.Hold or NoteKind.TouchHold ? 3 : 1);
                }).First();
                var name = new DirectoryInfo(song.Directory).Name;
                RenderFrame(chart, skin, time, PlayMode.AutoPlay, Path.Combine(output, $"{name}-{skin.Name}.png"));
                File.WriteAllText(Path.Combine(output, $"{name}-frame.txt"), $"{song.Title}\nMaster {chart.Level}\nFrame: {time:F6}s\nNotes: {chart.Notes.Count}");
            }
        }
    }

    [Fact]
    public void RepresentativeMotionStagesRenderAtThreeSpeeds()
    {
        _ = AvaloniaReady.Value;
        var chart = SimaiParser.ParseChart("(120){4},,,,1/3h[2:1]/B5/Ch[2:1]/8-4[2:1],,,,E");
        var output = Path.Combine(FindWorkspace(), "artifacts", "gameplay-validation", "skins", "motion");
        Directory.CreateDirectory(output);
        foreach (var speed in new[] { 3d, 7.5, 12d })
        foreach (var offset in new[] { -.48, -.28, -.1, .2, .6 })
            RenderFrame(chart, null, 2 + offset, PlayMode.AutoPlay, Path.Combine(output, $"speed-{speed:F1}-offset-{offset:F2}.png"), speed);
    }

    [Fact]
    public void AchievementDisplayRendersBeforeDuringAndAfterMisses()
    {
        _ = AvaloniaReady.Value;
        var chart = SimaiParser.ParseChart("(120){4},,,,1b,3,5,7,E");
        var output = Path.Combine(FindWorkspace(), "artifacts", "gameplay-validation", "skins", "achievement");
        Directory.CreateDirectory(output);
        foreach (var time in new[] { 1d, 2.7, 5d })
            RenderFrame(chart, null, time, PlayMode.Algorithm, Path.Combine(output, $"time-{time:F1}.png"));
    }

    [Fact]
    public void ApproachSpeedDoesNotMoveStarsAlreadySliding()
    {
        _ = AvaloniaReady.Value;
        var chart = SimaiParser.ParseChart("(120){4}1-5[2:1]*-3[4:1]/4w8[2:1],E");
        var output = Path.Combine(FindWorkspace(), "artifacts", "gameplay-validation", "skins", "slide-speed");
        Directory.CreateDirectory(output);
        byte[]? baseline = null;
        foreach (var speed in new[] { .25, 7.5, 20d })
        {
            var path = Path.Combine(output, $"approach-{speed:F2}.png");
            RenderFrame(chart, null, .8, PlayMode.AutoPlay, path, speed);
            var pixels = File.ReadAllBytes(path);
            if (baseline is null) baseline = pixels;
            else Assert.Equal(baseline, pixels);
        }
    }

    [Fact]
    public void NonCentralTouchHoldsRenderWithBuiltinAndAvailableSkins()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var chart = SimaiParser.ParseChart("(120){4}B2h[#2]/B3h[#2]/E3h[#2]/B6h[#2]/B7h[#2]/E7h[#2],E", first: 1);
        var output = Path.Combine(root, "artifacts", "gameplay-validation", "official-touchholds");
        Directory.CreateDirectory(output);
        var reference = Path.Combine(root, ".reference", "MajdataPlay-Skins");
        var packages = new string?[] { null }.Concat(Directory.Exists(reference) ? Directory.GetFiles(reference, "*.zip") : []);
        foreach (var package in packages)
        {
            using var skin = package is null ? null : SkinLibrary.Load(package);
            foreach (var time in new[] { .8, 1.2, 2.4 })
                RenderFrame(chart, skin, time, PlayMode.AutoPlay, Path.Combine(output, $"{skin?.Name ?? "BuiltIn"}-{time:F1}.png"));
        }
    }

    private static void RenderFrame(Chart chart, SkinPack? skin, double time, PlayMode mode, string path, double speed = 7.5)
    {
        var session = new PlaybackSession(chart, mode);
        session.Advance(time);
        RenderSession(session, skin, time, path, speed);
    }

    [Fact]
    public void PlaybackOverlayTracksJudgementsAndKeyboardControls()
    {
        _ = AvaloniaReady.Value;
        var oldDirectory = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-overlay-");
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile.FullName);
        MainWindow? window = null;
        try
        {
            window = new MainWindow();
            Assert.Equal("MaiPlay", window.Title);
            var chart = SimaiParser.ParseChart("(120){4}1,2,E", first: 1);
            var session = new PlaybackSession(chart, PlayMode.AutoPlay);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainWindow).GetField("_session", flags)!.SetValue(window, session);
            var update = typeof(MainWindow).GetMethod("UpdateFrame", flags)!;
            session.Seek(session.FinishTime + .1);
            update.Invoke(window, [session.FinishTime + .1]);
            Assert.Equal("2", window.FindControl<TextBlock>("CriticalPerfectText")!.Text);
            Assert.Equal("2 / 2 NOTES", window.FindControl<TextBlock>("NoteProgressText")!.Text);
            foreach (var name in new[] { "PerfectText", "GreatText", "GoodText", "MissText" })
                Assert.Equal("0", window.FindControl<TextBlock>(name)!.Text);
            var missed = new PlaybackSession(chart, PlayMode.Algorithm);
            missed.Seek(missed.FinishTime + .1);
            typeof(MainWindow).GetField("_session", flags)!.SetValue(window, missed);
            update.Invoke(window, [missed.FinishTime + .1]);
            Assert.Equal("2", window.FindControl<TextBlock>("MissText")!.Text);
            Assert.Equal("2 / 2 NOTES", window.FindControl<TextBlock>("NoteProgressText")!.Text);
            typeof(MainWindow).GetField("_session", flags)!.SetValue(window, session);
            session.Seek(0);
            update.Invoke(window, [0d]);
            Assert.Equal("0", window.FindControl<TextBlock>("CriticalPerfectText")!.Text);
            Assert.Equal("0 / 2 NOTES", window.FindControl<TextBlock>("NoteProgressText")!.Text);

            void Press(Key key, object? source = null) => typeof(MainWindow).GetMethod("OnKeyDown", flags | System.Reflection.BindingFlags.DeclaredOnly)!.Invoke(window,
                [window, new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = source ?? window }]);
            var rate = window.FindControl<ComboBox>("PlaybackRatePicker")!;
            Press(Key.Up);
            Assert.Equal(4, rate.SelectedIndex);
            Press(Key.Down);
            Assert.Equal(3, rate.SelectedIndex);
            Press(Key.Up, new TextBox());
            Assert.Equal(3, rate.SelectedIndex);
            rate.SelectedIndex = rate.ItemCount - 1;
            Press(Key.Up);
            Assert.Equal(rate.ItemCount - 1, rate.SelectedIndex);
            rate.SelectedIndex = 0;
            Press(Key.Down);
            Assert.Equal(0, rate.SelectedIndex);

            window.WindowState = WindowState.Maximized;
            window.FindControl<Button>("FullscreenButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(WindowState.FullScreen, window.WindowState);
            Press(Key.Escape);
            Assert.Equal(WindowState.Maximized, window.WindowState);
            Press(Key.F11);
            Assert.Equal(WindowState.FullScreen, window.WindowState);
            Press(Key.F11);
            Assert.Equal(WindowState.Maximized, window.WindowState);
        }
        finally
        {
            try { window?.Close(); }
            finally
            {
                Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", oldDirectory);
                profile.Delete(true);
            }
        }
    }

    [Fact]
    public void MinimumSizeMainPageAndSettingsPagesRemainUsable()
    {
        _ = AvaloniaReady.Value;
        var oldDirectory = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Path.Combine(Path.GetTempPath(), $"maiplay-ui-{Guid.NewGuid():N}");
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile);
        MainWindow? window = null;
        Window? host = null;
        try
        {
            window = new MainWindow();
            var page = (Control)window.Content!;
            var main = window.FindControl<Grid>("MainPage")!;
            var settings = window.FindControl<Border>("SettingsPanel")!;
            var play = window.FindControl<Button>("PlayButton")!;
            var field = window.FindControl<GameView>("Playfield")!;
            var open = window.FindControl<Button>("SettingsButton")!;
            var close = window.FindControl<Button>("CloseSettingsButton")!;
            var pageControls = new Control[][]
            {
                [window.FindControl<NumericUpDown>("TapSpeedInput")!, window.FindControl<NumericUpDown>("TouchSpeedInput")!,
                    window.FindControl<CheckBox>("SensorToggle")!, window.FindControl<CheckBox>("ContactHighlightToggle")!,
                    window.FindControl<CheckBox>("HandMarkerToggle")!,
                    window.FindControl<CheckBox>("HandTrailToggle")!, window.FindControl<CheckBox>("CelebrationToggle")!],
                [window.FindControl<Slider>("MusicSlider")!, window.FindControl<Slider>("SoundSlider")!, window.FindControl<CheckBox>("SoundToggle")!,
                    window.FindControl<NumericUpDown>("VisualOffsetInput")!],
                [window.FindControl<ComboBox>("ModePicker")!, window.FindControl<TextBlock>("InputLogHint")!,
                    window.FindControl<TextBlock>("InputHistoryText")!, window.FindControl<TextBlock>("ResultDetails")!,
                    window.FindControl<TextBlock>("SlideProgressText")!]
            };
            // Show a plain headless host so templates and visual descendants attach.
            // MainWindow itself stays unopened: its startup loader and audio never run.
            window.Content = null;
            host = new Window { Content = page, Width = 960, Height = 720, Background = window.Background,
                SystemDecorations = SystemDecorations.None };
            host.Show();
            var output = Path.Combine(FindWorkspace(), "artifacts", "normal-planner-validation", "layout");
            Directory.CreateDirectory(output);
            void Draw(string name)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
                Assert.Equal(new Size(960, 720), page.Bounds.Size);
                using var bitmap = new RenderTargetBitmap(new PixelSize(960, 720));
                bitmap.Render(host);
                bitmap.Save(Path.Combine(output, name));
            }
            void AssertVisible(Control control)
            {
                Assert.True(control.IsEffectivelyVisible, $"{control.Name} is not visible.");
                Assert.InRange(control.Bounds.Width, 1, 960);
                Assert.InRange(control.Bounds.Height, 1, 720);
                var start = control.TranslatePoint(default, page)!.Value;
                var end = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), page)!.Value;
                Assert.InRange(start.X, 0, 959);
                Assert.InRange(start.Y, 0, 719);
                Assert.InRange(end.X, 1, 960);
                Assert.InRange(end.Y, 1, 720);
            }
            Draw("main-960x720.png");
            AssertVisible(play);
            AssertVisible(window.FindControl<ComboBox>("PlaybackRatePicker")!);
            AssertVisible(window.FindControl<Button>("PreviousFrameButton")!);
            AssertVisible(window.FindControl<Button>("NextFrameButton")!);
            foreach (var name in new[] { "CriticalPerfectText", "PerfectText", "GreatText", "GoodText", "MissText", "NoteProgressText", "SideSongTitle" })
                AssertVisible(window.FindControl<TextBlock>(name)!);
            AssertVisible(window.FindControl<Button>("FullscreenButton")!);
            field.Chart = SimaiParser.ParseChart("(120){4}1,2,E", first: 1);
            Draw("playback-overlay-960x720.png");
            var flat = window.FindControl<Button>("FlatButton")!;
            var thirdPerson = window.FindControl<Button>("ThirdPersonButton")!;
            AssertVisible(thirdPerson);
            AssertVisible(window.FindControl<Button>("FirstPersonButton")!);
            AssertVisible(window.FindControl<Button>("DualButton")!);
            var replay = InputLog.Load(Path.Combine(FindWorkspace(), "samples", "HandReplay", "hands.json")).HandReplay!;
            field.HandReplay = replay;
            field.Session = new PlaybackSession(field.Chart, PlayMode.Algorithm, replay.Events);
            thirdPerson.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Draw("third-person-960x720.png");
            AssertVisible(flat);
            AssertVisible(thirdPerson);
            Assert.Equal(ViewLayout.ThirdPerson, field.Layout);
            Assert.Null(window.FindControl<Button>("OverviewButton"));
            flat.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(ViewLayout.Flat, field.Layout);
            AssertVisible(open);
            AssertVisible(window.FindControl<SplitButton>("OpenChartButton")!);
            AssertVisible(window.FindControl<ComboBox>("DifficultyPicker")!);
            Assert.InRange(field.Bounds.Width, 300, 960);
            Assert.InRange(field.Bounds.Height, 300, 720);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(settings.IsVisible);
            Assert.False(main.IsEnabled);
            var tabs = settings.GetVisualDescendants().OfType<TabControl>().Single();
            Assert.Equal(["显示", "声音", "判定与诊断"], tabs.Items.Cast<TabItem>().Select(t => t.Header));
            for (var i = 0; i < pageControls.Length; i++)
            {
                tabs.SelectedIndex = i;
                Draw($"settings-{i}-960x720.png");
                AssertVisible(tabs);
                AssertVisible(close);
                foreach (var control in pageControls[i]) AssertVisible(control);
            }
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(settings.IsVisible);
            Assert.True(main.IsEnabled);
            Assert.Equal("播放", Avalonia.Automation.AutomationProperties.GetName(play));
        }
        finally
        {
            host?.Close();
            window?.Close();
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", oldDirectory);
            if (Directory.Exists(profile)) Directory.Delete(profile, true);
        }
    }

    [Fact]
    public void HandwrittenReplayRendersActualGradesLongNotesAndSensors()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var sample = Path.Combine(root, "samples", "Gameplay");
        var chart = SimaiParser.LoadSong(Path.Combine(sample, "maidata.txt")).Charts.Single();
        var input = InputLog.Load(Path.Combine(sample, "inputs.json"));
        var output = Path.Combine(root, "artifacts", "hand-replay-validation", "input-feedback");
        Directory.CreateDirectory(output);
        var reference = Path.Combine(root, ".reference", "MajdataPlay-Skins");
        var packages = new string?[] { null }.Concat(Directory.Exists(reference) ? Directory.GetFiles(reference, "*.zip") : []);
        foreach (var package in packages)
        {
            using var skin = package is null ? null : SkinLibrary.Load(package);
            foreach (var time in new[] { 1.02, 1.95, 3.15, 4.2, 7.5, 13.25, 14.15, 14.5, 14.9, 17.6, 18.75, 20.1, 21.5, 22.03, 25.1, 25.85 })
            {
                var session = new PlaybackSession(chart, PlayMode.Algorithm, input.Events);
                session.Advance(time);
                var before = (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count);
                RenderSession(session, skin, time, Path.Combine(output, $"{skin?.Name ?? "BuiltIn"}-{time:F2}.png"), sensors: true);
                Assert.Equal(before, (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count));
            }
        }
    }

    private static void RenderSession(PlaybackSession session, SkinPack? skin, double time, string path, double speed = 7.5, bool sensors = false)
    {
        var chart = session.Chart;
        var view = new GameView { Chart = chart, Session = session, Time = time, Skin = skin, TapSpeed = speed, TouchSpeed = speed, ShowSensors = sensors };
        view.Measure(new Size(900, 900));
        view.Arrange(new Rect(0, 0, 900, 900));
        using var bitmap = new RenderTargetBitmap(new PixelSize(900, 900));
        bitmap.Render(view);
        bitmap.Save(path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreviewRequiresItsOwnHandLogAndLeavesSavedSettingsAlone(bool available)
    {
        _ = AvaloniaReady.Value;
        var old = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-preview-");
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Avalonia.Threading.AvaloniaSynchronizationContext());
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile.FullName);
        try
        {
            var sample = Path.Combine(FindWorkspace(), "samples", "HandReplay");
            var window = new MainWindow();
            try
            {
                var input = Path.Combine(sample, available ? "hands.json" : "missing.json");
                Initialize(window, [sample, "--difficulty", "4", "--input", input,
                    "--preview-at", "2.375", "--preview-name", "A 原手顺"]);
                var field = window.FindControl<GameView>("Playfield")!;
                Assert.Equal(available, field.HasHandMotion);
                if (available)
                {
                    Assert.EndsWith("A 原手顺", window.Title);
                    Assert.Equal(4, field.Chart?.Difficulty);
                    if (window.FindControl<SeekTimeline>("Progress")!.IsEnabled)
                        Assert.Equal(2.375, field.Time, 3);
                }
                else
                {
                    Assert.Null(field.Session);
                    Assert.Contains("输入日志无法读取", window.FindControl<TextBlock>("SettingsStatus")!.Text);
                }
            }
            finally { window.Close(); }
            Assert.False(File.Exists(Path.Combine(profile.FullName, "settings.json")));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", old);
            profile.Delete(true);
        }
    }

    private static void Initialize(MainWindow window, string[] args)
    {
        var init = window.InitializeAsync(args);
        while (!init.IsCompleted)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(init.IsCompletedSuccessfully, init.Exception?.ToString());
    }

    [Fact]
    public void SidebarFollowsDifficultyAndClearsPreviousSongMetadata()
    {
        _ = AvaloniaReady.Value;
        var old = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-info-");
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Avalonia.Threading.AvaloniaSynchronizationContext());
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile.FullName);
        var window = new MainWindow();
        var host = new Window { Width = 960, Height = 720, Background = window.Background, SystemDecorations = SystemDecorations.None };
        try
        {
            var folder = profile.CreateSubdirectory("Tempo");
            File.WriteAllText(Path.Combine(folder.FullName, "maidata.txt"), """
                &title=Tempo
                &artist=MaiPlay
                &des=默认谱师
                &inote_4=(120)1,E
                &des_5=BEYOND THE MEMORiES
                &inote_5=(88.8)1,(180)2,E
                """);
            File.Copy(Path.Combine(AppSettings.AssetDirectory("Light2-星鹿"), "TapSkins", "tap.png"),
                Path.Combine(folder.FullName, "jacket.png"));
            Initialize(window, [folder.FullName]);
            var page = window.Content;
            window.Content = null;
            host.Content = page;
            host.Show();
            string? Text(string name) => window.FindControl<TextBlock>(name)!.Text;
            var image = window.FindControl<Image>("SongCover")!;
            var field = window.FindControl<GameView>("Playfield")!;
            var cover = Assert.IsType<Bitmap>(image.Source);
            Assert.Same(cover, field.Cover);
            Assert.Equal("BEYOND THE MEMORiES", Text("DesignerText"));
            Assert.Equal("88.8–180", Text("BpmText"));
            foreach (var view in new[] { "DualButton", "FlatButton", "ThirdPersonButton", "FirstPersonButton" })
            {
                window.FindControl<Button>(view)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                host.UpdateLayout();
                Assert.True(image.IsEffectivelyVisible);
                Assert.True(window.FindControl<TextBlock>("BpmText")!.IsEffectivelyVisible);
                Assert.Same(cover, image.Source);
                if (view is "DualButton" or "FlatButton")
                {
                    var path = Path.Combine(FindWorkspace(), "artifacts", "song-info");
                    Directory.CreateDirectory(path);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(960, 720));
                    bitmap.Render(host);
                    bitmap.Save(Path.Combine(path, view + ".png"));
                }
            }
            window.FindControl<ComboBox>("DifficultyPicker")!.SelectedIndex = 0;
            Assert.Equal("默认谱师", Text("DesignerText"));
            Assert.Equal("120", Text("BpmText"));
            Assert.Same(cover, image.Source);
            var other = Path.Combine(profile.FullName, "maidata.txt");
            File.WriteAllText(other, "(160)2,E");
            Initialize(window, [other]);
            Assert.Null(image.Source);
            Assert.Null(field.Cover);
            Assert.True(window.FindControl<PathIcon>("CoverPlaceholder")!.IsVisible);
            Assert.Equal("—", Text("DesignerText"));
            Assert.Equal("160", Text("BpmText"));
        }
        finally
        {
            host.Close();
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", old);
            profile.Delete(true);
        }
    }

    [Fact]
    public void ChartMirrorPickerReplansFromTheOriginalAndClearsOldHands()
    {
        _ = AvaloniaReady.Value;
        var old = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-mirror-");
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Avalonia.Threading.AvaloniaSynchronizationContext());
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile.FullName);
        var window = new MainWindow();
        try
        {
            var path = Path.Combine(profile.FullName, "maidata.txt");
            File.WriteAllText(path, "&title=Mirror\n&inote_5=(120)1,2,E\n&inote_6=(120)8,7,E");
            Initialize(window, [path]);
            var field = window.FindControl<GameView>("Playfield")!;
            var picker = window.FindControl<ComboBox>("MirrorPicker")!;
            var calculate = window.FindControl<Button>("GeneratePlanButton")!;
            var original = field.Chart;
            Assert.Equal(0, picker.SelectedIndex);
            picker.SelectedIndex = 1;
            var vertical = field.Chart!;
            Assert.Equal(4, vertical.Notes[0].StartPosition);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (Equals(calculate.Content, "取消计算"))
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            Assert.True(field.HasHandMotion);
            Assert.Same(vertical, field.Session!.Chart);
            Assert.Equal("AP+", window.FindControl<TextBlock>("PlanApText")!.Text);
            Assert.Equal("2 / 2", window.FindControl<TextBlock>("PlanCriticalPerfectText")!.Text);
            Assert.Contains(field.HandReplay!.Events, e => e.IsDown && e.Area == "4" && e.Channel == InputChannel.Button);
            picker.SelectedIndex = 2;
            Assert.False(field.HasHandMotion);
            Assert.Equal("计算手顺", calculate.Content);
            Assert.Equal(8, field.Session!.Chart.Notes[0].StartPosition);
            picker.SelectedIndex = 3;
            Assert.Equal(5, field.Chart!.Notes[0].StartPosition);
            window.FindControl<ComboBox>("DifficultyPicker")!.SelectedIndex = 1;
            Assert.Equal(4, field.Chart!.Notes[0].StartPosition);
            window.FindControl<ComboBox>("DifficultyPicker")!.SelectedIndex = 0;
            picker.SelectedIndex = 0;
            Assert.Same(original, field.Chart);
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", old);
            profile.Delete(true);
        }
    }

    [Fact]
    public void AlgorithmWorkspaceWaitsForExplicitCalculationAndKeepsItsView()
    {
        _ = AvaloniaReady.Value;
        var old = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-workspace-").FullName;
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Avalonia.Threading.AvaloniaSynchronizationContext());
        Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile);
        var window = new MainWindow();
        var host = new Window { Width = 1220, Height = 820, Background = window.Background, SystemDecorations = SystemDecorations.None };
        try
        {
            var page = (Control)window.Content!;
            window.Content = null;
            host.Content = page;
            var chart = Environment.GetEnvironmentVariable("MAIPLAY_TEST_CHART");
            Initialize(window, chart is null ? [] : [chart]);
            host.Show();
            var field = window.FindControl<GameView>("Playfield")!;
            Assert.Equal(PlayMode.Algorithm, field.Session?.Mode);
            Assert.False(field.HasHandMotion);
            Assert.Equal(ViewLayout.Dual, field.Layout);
            if (chart is null) Assert.Equal(14, field.Chart?.Notes.Count);
            else Assert.True(field.Chart?.Notes.Count > 0);
            Assert.Equal("Light2-星鹿", field.Skin?.Name);
            Assert.True(window.FindControl<Button>("PreviewSoundButton")!.IsEnabled);
            Assert.Null(window.FindControl<TextBlock>("AssetsStatus"));
            var calculate = window.FindControl<Button>("GeneratePlanButton")!;
            Assert.True(calculate.IsEnabled);
            Assert.Equal("计算手顺", calculate.Content);
            Assert.False(window.FindControl<Button>("PlayButton")!.IsEnabled);
            var path = Path.Combine(FindWorkspace(), "artifacts", "third-person");
            Directory.CreateDirectory(path);
            // 待机动画会持续安排重绘。跳过后台定时器，截图时显式布局和绘制。
            void ProcessCallbacks() => Avalonia.Threading.Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Default);
            void Draw(string name)
            {
                ProcessCallbacks();
                host.UpdateLayout();
                using var bitmap = new RenderTargetBitmap(new PixelSize(1220, 820));
                bitmap.Render(host);
                bitmap.Save(Path.Combine(path, name + ".png"));
            }
            Draw("idle");
            Assert.Equal(240, field.Camera.SidebarWidth);
            Assert.True(window.FindControl<StackPanel>("SideTitle")!.IsVisible);
            Assert.Equal(window.FindControl<TextBlock>("SongTitle")!.Text, window.FindControl<TextBlock>("SideSongTitle")!.Text);
            Assert.Null(field.RenderFailure);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("取消计算", calculate.Content);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(field.HasHandMotion);
            Assert.Equal("计算手顺", calculate.Content);
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (Equals(calculate.Content, "取消计算"))
            {
                ProcessCallbacks();
                Thread.Sleep(5);
            }
            Assert.True(field.HasHandMotion);
            Assert.Equal("重新计算", calculate.Content);
            var previousReplay = field.HandReplay;
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(previousReplay, field.HandReplay);
            Assert.Equal("重新计算", calculate.Content);
            Assert.Equal(ViewLayout.Dual, field.Layout);
            var timeline = window.FindControl<SeekTimeline>("Progress")!;
            if (timeline.IsEnabled)
            {
                var point = timeline.TranslatePoint(new Point(8 + (timeline.Bounds.Width - 16) * .49, 16), host)!.Value;
                host.MouseDown(point, MouseButton.Left);
                host.MouseUp(point, MouseButton.Left);
                Assert.True(field.Time > 5);
            }
            var preview = chart is null ? "workspace" : "dense";
            Draw(preview);
            var insetPortrait = window.FindControl<CheckBox>("InsetPortraitToggle")!;
            var session = field.Session;
            var timeBeforeToggle = field.Time;
            insetPortrait.IsChecked = true;
            Assert.True(field.Camera.InsetPortrait);
            Assert.True(AppSettings.Load().Camera.InsetPortrait);
            Draw(preview + "-portrait");
            Assert.Same(session, field.Session);
            Assert.Equal(timeBeforeToggle, field.Time);
            Assert.Same(previousReplay, field.HandReplay);
            var issues = window.FindControl<ComboBox>("PlanIssuePicker")!;
            if (issues.IsVisible)
            {
                var time = field.Time;
                issues.SelectedIndex = 0;
                Assert.NotEqual(time, field.Time);
            }
            window.FindControl<Button>("FlatButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(ViewLayout.Flat, field.Layout);
            Assert.False(window.FindControl<StackPanel>("SideTitle")!.IsVisible);
            Draw(preview + "-flat");
        }
        finally
        {
            host.Close();
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", old);
            Directory.Delete(profile, true);
        }
    }

    [Fact]
    public void FixedAssetsOverrideLegacyChoicesWithoutResettingVolume()
    {
        _ = AvaloniaReady.Value;
        var old = Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY");
        var profile = Directory.CreateTempSubdirectory("maiplay-defaults-").FullName;
        try
        {
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", profile);
            File.WriteAllText(Path.Combine(profile, "settings.json"),
                """{"SelectedSkin":"old.zip","SoundDirectory":"old","SoundVolume":0.33,"TapSpeed":8.5}""");
            var settings = AppSettings.Load();
            Assert.Equal(.33, settings.SoundVolume);
            Assert.Equal(8.5, settings.TapSpeed);
            Assert.Equal(0m, settings.VisualOffsetMs);
            Assert.True(settings.CelebrateEnding);
            settings.CelebrateEnding = false;
            settings.VisualOffsetMs = -22.5m;
            settings.Save();
            Assert.False(AppSettings.Load().CelebrateEnding);
            Assert.Equal(-22.5m, AppSettings.Load().VisualOffsetMs);
            var json = File.ReadAllText(Path.Combine(profile, "settings.json"));
            Assert.DoesNotContain("SelectedSkin", json);
            Assert.DoesNotContain("SoundDirectory", json);
            Assert.EndsWith("Light2-星鹿", AppSettings.AssetDirectory("Light2-星鹿"));
            var file = Path.Combine(profile, "settings.json");
            File.WriteAllText(file, """{"ThirdPerson":false}""");
            Assert.Equal(ViewLayout.Flat, AppSettings.Load().Layout);
            File.WriteAllText(file, """{"ThirdPerson":true}""");
            var migrated = AppSettings.Load();
            Assert.Equal(ViewLayout.ThirdPerson, migrated.Layout);
            migrated.Layout = ViewLayout.Dual;
            Assert.False(migrated.Camera.InsetPortrait);
            migrated.Camera.InsetPortrait = true;
            migrated.Camera.Portrait = false;
            migrated.Camera.Yaw = .8f;
            migrated.Save();
            var restored = AppSettings.Load();
            Assert.Equal(ViewLayout.Dual, restored.Layout);
            Assert.Equal(.8f, restored.Camera.Yaw);
            Assert.False(restored.Camera.Portrait);
            Assert.True(restored.Camera.InsetPortrait);
            Assert.DoesNotContain("ThirdPerson", File.ReadAllText(file));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY", old);
            Directory.Delete(profile, true);
        }
    }

    [Fact]
    public void AllEightKeyFacesRotateTowardGlassOnTheirOwnHinges()
    {
        _ = AvaloniaReady.Value;
        var asset = new CabinetAsset((_, _) => { }, _ => { });
        var normal = System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitZ, CabinetAsset.Panel);
        for (int index = 0; index < 8; index++)
        {
            var hinge = asset.Keys[index];
            var radial = System.Numerics.Vector3.Cross(normal, hinge.Axis);
            var center = radial * (float)CabinetModel.ButtonRadius;
            var down = System.Numerics.Vector3.Transform(center, hinge.At(1));
            Assert.InRange(System.Numerics.Vector3.Distance(hinge.Origin,
                System.Numerics.Vector3.Transform(hinge.Origin, hinge.At(1))), 0, .0001f);
            Assert.True(System.Numerics.Vector3.Dot(down - center, normal) < 0);
            Assert.Contains(asset.Batches, b => b.Key == index && b.Count > 0);

            var point = SlidePath.ButtonPosition(index + 1, CabinetGeometry.ButtonRadius);
            var replay = new HandReplay([new(HandSide.Right, [
                new(0, point, [new("finger", InputChannel.Button, default, .035)]), new(1, point, [])])]);
            var pose = PlayerMotion.ForReplay(replay).At(.5);
            var presses = new float[8];
            float up = asset.FingerLift(pose.Right, presses);
            presses[index] = 1;
            float held = asset.FingerLift(pose.Right, presses);
            Assert.Equal(hinge.FaceHeight(1), held, 5);
            Assert.InRange((up - held) * CabinetAsset.Radius, .0029f, .0032f);
            Assert.Equal(0, asset.FingerLift(pose.Left, presses));
        }
    }

    [Fact]
    public void KeyTravelMergesHandsAndReconstructsAfterSeeking()
    {
        var buttons = new ButtonMotion([
            new(1, InputChannel.Button, "4", true, "left"),
            new(1.1, InputChannel.Button, "4", true, "right"),
            new(1.2, InputChannel.Button, "4", false, "left"),
            new(1.3, InputChannel.Button, "4", false, "right"),
            new(2, InputChannel.Button, "8", true),
            new(2, InputChannel.Button, "8", false)]);
        var halfway = buttons.At(3, 1.015);
        Assert.InRange(halfway, .1f, .95f);
        Assert.Equal(1, buttons.At(3, 1.25));
        Assert.InRange(buttons.At(3, 1.32), .1f, .95f);
        Assert.True(buttons.At(3, 1.37) < 0);
        Assert.InRange(Math.Abs(buttons.At(3, 1.6)), 0, .001f);
        Assert.True(buttons.At(7, 2.012) > .1f);
        Assert.Equal(0, buttons.At(7, 1.99));
        Assert.Equal(halfway, buttons.At(3, 1.015));
    }

    [Fact]
    public void BothHandsReachUpperButtonsWithFiveRoundedFingers()
    {
        _ = AvaloniaReady.Value;
        HandTrack Hold(HandSide side, int key)
        {
            var point = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
            return new(side, [new(0, point, [new("finger", InputChannel.Button, default, .035)]), new(1, point, [])]);
        }
        var pose = PlayerMotion.ForReplay(new HandReplay([Hold(HandSide.Left, 8), Hold(HandSide.Right, 1)])).At(.5);
        var mesh = new CharacterMesh();
        foreach (var (arm, side) in new[] { (pose.Left, -1), (pose.Right, 1) })
        {
            mesh.Vertices.Clear();
            mesh.Indices.Clear();
            PlayerModel.DrawArm(mesh, arm, side);
            // 每个圆头末端的截面收为一点，排除掌心内的收口。
            var tips = mesh.Vertices.GroupBy(v => v.Position)
                .Where(g => g.Count() > 2 && System.Numerics.Vector3.Distance(g.Key, arm.Palm) > .14f)
                .Select(g => PanelSpace.Local(g.Key)).ToArray();
            Assert.Equal(5, tips.Length);
            Assert.InRange(tips.Min(t => t.Z), .001f, .045f);
            Assert.All(mesh.Vertices, v => Assert.True(float.IsFinite(v.Normal.LengthSquared())));
        }
        mesh.Build(pose);
        using var stage = new StageRenderer();
        var image = stage.Render(new Size(1376, 810), ViewLayout.Dual, new CameraSettings { SidebarWidth = 240 },
            pose, mesh, 0, [1, 0, 0, 0, 0, 0, 0, 1], null, false);
        var output = Directory.CreateDirectory(Path.Combine(FindWorkspace(), "artifacts", "third-person"));
        image.Save(Path.Combine(output.FullName, "upper-buttons.png"));
    }

    [Fact]
    public void WristPosesOnLowerKeysAndAcrossPanel()
    {
        _ = AvaloniaReady.Value;
        var size = new Size(570, 430);
        using var image = new RenderTargetBitmap(new PixelSize(1140, 860));
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        using (var dc = image.CreateDrawingContext())
        {
            dc.FillRectangle(Avalonia.Media.Brushes.DimGray, new Rect(0, 0, 1140, 860));
            for (int i = 0; i < 4; i++)
            {
                var contact = new HandContact("palm", InputChannel.Touch, default, .1);
                HandTrack Track(HandSide side, ChartPoint point) => new(side, [
                    new(1, point, [contact]), new(1.1, point, []), new(1.4, point, [contact]), new(1.5, point, [])]);
                var replay = new HandReplay([
                    Track(HandSide.Left, i >= 2 ? new(.4, -.88) : new(-1.05, -.38)),
                    Track(HandSide.Right, i >= 2 ? new(-.7, .22) : new(-.42, 1.05))]);
                var pose = new PlayerMotion(replay).At(i == 0 ? 0 : 1.05);
                using var offset = dc.PushTransform(Matrix.CreateTranslation((i % 2) * size.Width, (i / 2) * size.Height));
                using var clip = dc.PushClip(new Rect(size));
                var camera = new CameraSettings { Yaw = i == 3 ? -.94f : 1.12f, Pitch = .49f, Distance = 13.3f };
                mesh.Build(pose);
                dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));
            }
        }
        var output = Directory.CreateDirectory(Path.Combine(FindWorkspace(), "artifacts", "third-person"));
        image.Save(Path.Combine(output.FullName, "wrists.png"));
    }

    [Fact]
    public void BentElbowHasAConvexOuterContour()
    {
        _ = AvaloniaReady.Value;
        // 右手打到右上方外键时，从肩后看手肘外沿不应出现两个凸起。
        var right = new ArmPose(new(1.395f, -.359f, 2.14f), new(1.826f, -.468f, .876f),
            new(.931f, .303f, .242f), new(1.035f, .448f, .047f));
        var left = new ArmPose(new(-.685f, -.359f, 2.14f), new(-.968f, -1.18f, 1.119f),
            new(.194f, -1.014f, .473f), new(.388f, -.969f, .3f));
        var pose = new PlayerPose(new(.355f, -.359f, 2.51f), new(.149f, -2.73f, 2.63f), left, right);
        var size = new Size(300, 280);
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        var camera = new CameraSettings { HideCabinet = true, Yaw = .92f, Pitch = .16f,
            X = right.Elbow.X, Y = right.Elbow.Y, Z = right.Elbow.Z, Distance = 4.1f };
        mesh.Build(pose);
        using var image = new RenderTargetBitmap(new PixelSize(300, 280));
        using (var dc = image.CreateDrawingContext())
            dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));

        var pixels = new byte[300 * 280 * 4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { image.CopyPixels(new PixelRect(0, 0, 300, 280), pin.AddrOfPinnedObject(), pixels.Length, 300 * 4); }
        finally { pin.Free(); }
        int Edge(int y)
        {
            for (int x = 299; x >= 0; x--)
                if (pixels[(y * 300 + x) * 4 + 1] >= 80) return x;
            throw new InvalidOperationException($"手臂未覆盖第 {y} 行");
        }
        // 弧段中点应在弦外，容许 1 像素的抗锯齿误差。
        for (int y = 125; y <= 165; y += 5)
            Assert.True(Edge(y) + 1 >= (Edge(y - 20) + Edge(y + 20)) * .5, $"手肘在第 {y} 行内凹");
    }

    [Fact]
    public void PlayerModelRendersFromFrontSideAndBack()
    {
        _ = AvaloniaReady.Value;
        const float unit = PlayerModel.Unit;
        System.Numerics.Vector3 PointOnModel(float x, float down, float front = 0) =>
            new(x * unit, (468 - down) * unit - 5.06f, 2.13f - front * unit);
        ArmPose Rest(int side) => new(PointOnModel(80 * side, 134), PointOnModel(122 * side, 215, 12),
            PointOnModel(121 * side, 282, 41), PointOnModel(118 * side, 302, 44));
        var pose = new PlayerPose(PointOnModel(0, 134), PointOnModel(0, 307), Rest(-1), Rest(1));
        using var image = new RenderTargetBitmap(new PixelSize(1200, 660));
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        var size = new Size(400, 660);
        using (var dc = image.CreateDrawingContext())
        {
            dc.FillRectangle(Avalonia.Media.Brushes.White, new Rect(0, 0, 1200, 660));
            for (int i = 0; i < 3; i++)
            {
                using var offset = dc.PushTransform(Matrix.CreateTranslation(i * size.Width, 0));
                var target = PointOnModel(0, 234);
                var camera = new CameraSettings { HideCabinet = true, Yaw = (2 - i) * MathF.PI / 2, Pitch = 0,
                    X = target.X, Y = target.Y, Z = target.Z, Distance = 24.5f };
                mesh.Build(pose);
                dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));
            }
        }
        var output = Directory.CreateDirectory(Path.Combine(FindWorkspace(), "artifacts", "third-person"));
        image.Save(Path.Combine(output.FullName, "character.png"));
        var pixel = new byte[4];
        int BlueAt(int x, int y)
        {
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { image.CopyPixels(new PixelRect(x, y, 1, 1), pin.AddrOfPinnedObject(), 4, 4); }
            finally { pin.Free(); }
            return pixel[image.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? 0 : 2];
        }
        Assert.InRange(BlueAt(200, 300), 150, 245); // 奶白腹部
        Assert.InRange(BlueAt(1000, 300), 0, 110); // 背部不能透出腹斑
        Assert.InRange(BlueAt(600, 300), 0, 110); // 侧面手臂
        Assert.InRange(BlueAt(166, 88), 0, 50); // 瞳孔
    }

    [Theory]
    [InlineData(.78f, .19f, .7f)]
    [InlineData(-.9f, .65f, 1.1f)]
    [InlineData(.3f, .3f, .25f)]
    public void CabinetScreenClipsMissedNotesToTheProjectedCircle(float yaw, float pitch, float zoom)
    {
        _ = AvaloniaReady.Value;
        var camera = new CameraSettings { Yaw = yaw, Pitch = pitch, Distance = 14.5f / zoom };
        var session = new PlaybackSession(SimaiParser.ParseChart("(120){4}1,2,E", first: 1), PlayMode.Algorithm);
        using var scene = new ReplayScene();
        byte[] Frame(double? coordinate)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(800, 480));
            using (var context = bitmap.CreateDrawingContext())
                scene.Draw(context, new Size(800, 480), ViewLayout.ThirdPerson, camera,
                    null, session, false, null, 0, dc =>
                {
                    if (coordinate is not { } d) return;
                    // 肩后视角会被角色挡住一侧，在四个象限放置同一音符。
                    foreach (int x in new[] { -1, 1 })
                    foreach (int y in new[] { -1, 1 })
                        dc.DrawEllipse(Avalonia.Media.Brushes.White, null, new(x * d, y * d), .4, .4);
                }, -1);
            Assert.Null(scene.Failure);
            using var memory = new MemoryStream();
            bitmap.Save(memory);
            return memory.ToArray();
        }

        var blank = Frame(null);
        // 判定线外的星头仍然可见，越过玻璃圆周的部分由圆屏网格裁掉。
        Assert.False(blank.SequenceEqual(Frame(3.4)));
        Assert.False(blank.SequenceEqual(Frame(3.7)));
        AssertSameScene(blank, Frame(4.3));
    }

    [Fact]
    public void AllPerfectRequiresEveryNoteToFinishWithoutGreatGoodOrMiss()
    {
        var chart = SimaiParser.LoadSong(Path.Combine(FindWorkspace(), "samples", "HandReplay")).Charts.Single();
        var session = new PlaybackSession(chart, PlayMode.AutoPlay);
        Assert.False(AllPerfect.Achieved(session));
        session.Advance(session.FinishTime);
        Assert.True(AllPerfect.Achieved(session));
        var missed = new PlaybackSession(chart, PlayMode.Algorithm);
        missed.Advance(missed.FinishTime);
        Assert.False(AllPerfect.Achieved(missed));
    }

    [Fact]
    public void AllPerfectFollowsLastNoteEndOnceEvenWithLongOutro()
    {
        var chart = SimaiParser.LoadSong(Path.Combine(FindWorkspace(), "samples", "HandReplay")).Charts.Single();
        var slide = chart.Notes.First(n => n.Kind == NoteKind.Slide) with { Id = 0 };
        var tap = new ChartNote { Id = 1, Kind = NoteKind.Tap, Time = slide.EndTime - .1 };
        var session = new PlaybackSession(chart with { Notes = [slide, tap], Duration = slide.EndTime + 45 }, PlayMode.AutoPlay);
        Assert.Null(AllPerfect.Schedule(session, session.Advance(tap.Time)));
        Assert.Equal(slide.EndTime + .3, AllPerfect.Schedule(session, session.Advance(slide.EndTime)));
        Assert.Null(AllPerfect.Schedule(session, session.Advance(session.FinishTime)));
        session.Seek(slide.EndTime + 1);
        Assert.Null(AllPerfect.Schedule(session, session.Advance(session.FinishTime)));
    }

    // ANGLE 在相同场景的重复绘制中偶尔会出现一个色阶的舍入差异。
    private static void AssertSameScene(byte[] expected, byte[] actual)
    {
        if (expected.SequenceEqual(actual)) return;
        static byte[] Pixels(byte[] encoded)
        {
            using var image = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(encoded));
            var size = image.PixelSize;
            var pixels = new byte[size.Width * size.Height * 4];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { image.CopyPixels(new PixelRect(size), pin.AddrOfPinnedObject(), pixels.Length, size.Width * 4); }
            finally { pin.Free(); }
            return pixels;
        }
        var a = Pixels(expected);
        var b = Pixels(actual);
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) Assert.InRange(Math.Abs(a[i] - b[i]), 0, 1);
    }

    [Fact]
    public void PlannedSweepReconstructsTheSameFrameAfterViewChangesAndBackwardSeek()
    {
        _ = AvaloniaReady.Value;
        var chart = SimaiParser.ParseChart("(180){#0.061}2,3,4,1/5,8,7,6,1h[#0.5]/5h[#0.5],E", first: 1.003);
        var replay = HumanPlanner.Plan(chart).Replay;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var field = new GameView { Chart = chart, Session = session, HandReplay = replay, Buttons = new(replay.Events) };
        var host = new Window { Content = field, Width = 640, Height = 400, SystemDecorations = SystemDecorations.None };
        host.Show();
        try
        {
            host.UpdateLayout();
            byte[] Draw(ViewLayout layout)
            {
                field.Layout = layout;
                field.Time = session.Time;
                using var image = new RenderTargetBitmap(new PixelSize(640, 400));
                image.Render(host);
                Assert.Null(field.RenderFailure);
                using var buffer = new MemoryStream();
                image.Save(buffer);
                return buffer.ToArray();
            }

            session.Advance(1.205);
            Assert.True(field.HasHandMotion);
            Assert.True(session.DXScore > 0);
            var state = (session.Time, session.DXScore, session.Combo, session.InputHistory.Count);
            var motion = PlayerMotion.ForReplay(replay);
            var pose = motion.At(state.Time);
            var frames = Enum.GetValues<ViewLayout>().ToDictionary(layout => layout, Draw);
            session.Advance(session.FinishTime);
            Assert.Equal(session.MaximumDXScore, session.DXScore);
            Draw(ViewLayout.Dual);
            session.Seek(state.Time);
            foreach (var (layout, frame) in frames.Reverse())
                if (layout == ViewLayout.Flat) Assert.Equal(frame, Draw(layout));
                else AssertSameScene(frame, Draw(layout));
            Assert.Equal(pose, motion.At(session.Time));
            Assert.Equal(state, (session.Time, session.DXScore, session.Combo, session.InputHistory.Count));
        }
        finally { host.Close(); }
    }

    [Theory]
    [InlineData(720, 524)]
    [InlineData(1280, 720)]
    [InlineData(720, 1440)]
    public void PortraitInsetKeepsItsAspectAndStaysInsideThePlayfield(double width, double height)
    {
        var size = new Size(width, height);
        var camera = new CameraSettings { InsetPortrait = true, InsetX = .25, InsetY = .2 };
        var original = camera.Inset(size);
        camera.ResizeInset(size, original, new Vector(0, -30));
        var smaller = camera.Inset(size);
        Assert.True(smaller.Height < original.Height);
        Assert.Equal(original.Left, smaller.Left, 6);
        Assert.Equal(original.Top, smaller.Top, 6);
        camera.MoveInset(size, smaller, new Vector(width, height));
        var moved = camera.Inset(size);
        Assert.Equal(width - 10, moved.Right, 6);
        Assert.Equal(height - 10, moved.Bottom, 6);
        camera.ResizeInset(size, moved, new Vector(width, height));
        var resized = camera.Inset(size);
        Assert.Equal(9d / 16, resized.Width / resized.Height, 6);
        Assert.True(new Rect(size).Contains(resized));
    }

    [Fact]
    public void ThirdPersonCameraChangesOnlyTheImageDuringPlayback()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var directory = Path.Combine(root, "samples", "HandReplay");
        var chart = SimaiParser.LoadSong(directory).Charts.Single();
        var log = InputLog.Load(Path.Combine(directory, "hands.json"));
        var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        session.Advance(3.02);
        var before = (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count);
        var path = AppSettings.AssetDirectory("Light2-星鹿");
        using var skin = Directory.Exists(path) ? SkinLibrary.Load(path) : null;
        if (skin != null) Assert.Empty(skin.Warnings);
        var field = new GameView { Chart = chart, Session = session, HandReplay = log.HandReplay, Time = session.Time, Skin = skin };
        var host = new Window { Content = field, Width = 868, Height = 500, SystemDecorations = SystemDecorations.None };
        host.Show();
        try
        {
            var output = Path.Combine(root, "artifacts", "third-person");
            Directory.CreateDirectory(output);
            byte[] Draw(string name)
            {
                field.InvalidateVisual();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
                using var bitmap = new RenderTargetBitmap(new PixelSize(868, 500));
                bitmap.Render(host);
                var path = Path.Combine(output, name + ".png");
                bitmap.Save(path);
                return File.ReadAllBytes(path);
            }
            var flat = Draw("flat");
            field.Layout = ViewLayout.ThirdPerson;
            var overShoulder = Draw("third-person");
            session.Seek(0);
            field.Time = 0;
            Draw("third-ready");
            session.Seek(before.Time);
            field.Time = session.Time;
            Assert.Null(field.RenderFailure);
            field.Layout = ViewLayout.FirstPerson;
            Assert.True(field.Camera.Portrait);
            var portrait = Draw("portrait");
            field.Camera.Portrait = false;
            var first = Draw("first-person");
            Assert.False(first.SequenceEqual(portrait));
            field.Layout = ViewLayout.Dual;
            var dual = Draw("dual");
            Assert.False(dual.SequenceEqual(first));
            Assert.False(first.SequenceEqual(overShoulder));
            var inset = field.Camera.Inset(field.Bounds.Size);
            field.Camera.InsetPortrait = true;
            var vertical = field.Camera.Inset(field.Bounds.Size);
            Assert.Equal(9d / 16, vertical.Width / vertical.Height, 6);
            Assert.False(dual.SequenceEqual(Draw("dual-portrait")));
            var corner = vertical.BottomRight - new Vector(8, 8);
            host.MouseDown(corner, MouseButton.Left);
            host.MouseMove(corner + new Vector(30, 60));
            host.MouseUp(corner + new Vector(30, 60), MouseButton.Left);
            Assert.True(field.Camera.Inset(field.Bounds.Size).Height > vertical.Height);
            Draw("dual-portrait-large");
            field.Camera.InsetPortrait = false;
            Assert.Equal(inset, field.Camera.Inset(field.Bounds.Size));
            var originalDistance = field.Camera.Distance;
            host.MouseWheel(new Point(field.Bounds.Width / 2, 180), new Vector(0, 1));
            Assert.True(field.Camera.EyeDistance < CameraSettings.DefaultEyeDistance);
            Assert.Equal(originalDistance, field.Camera.Distance);
            host.MouseWheel(inset.Center, new Vector(0, 1));
            Assert.True(field.Camera.Distance < originalDistance);
            host.MouseDown(inset.Center, MouseButton.Right);
            host.MouseMove(inset.Center + new Vector(-35, 10));
            host.MouseUp(inset.Center + new Vector(-35, 10), MouseButton.Right);
            Assert.NotEqual(0, field.Camera.X);
            var handle = new Point(inset.Center.X, inset.Top + 8);
            host.MouseDown(handle, MouseButton.Left);
            host.MouseMove(handle + new Vector(50, 20));
            host.MouseUp(handle + new Vector(50, 20), MouseButton.Left);
            Assert.Equal(10, inset.Left);
            Assert.True(field.Camera.Inset(field.Bounds.Size).Left > inset.Left);
            field.Camera = new CameraSettings();
            field.Layout = ViewLayout.ThirdPerson;
            Assert.False(flat.SequenceEqual(overShoulder));
            field.Camera.Reset(.97f, .25f, 17);
            var wide = Draw("wide");
            using (var cover = new Bitmap(Path.Combine(AppSettings.AssetDirectory("Light2-星鹿"), "TapSkins", "tap.png")))
            {
                field.Cover = cover;
                Assert.False(wide.SequenceEqual(Draw("cover")));
                field.Cover = null;
                AssertSameScene(wide, Draw("no-cover"));
            }
            field.Camera.Reset();
            field.Time = session.FinishTime;
            field.Ending = .5;
            Assert.False(overShoulder.SequenceEqual(Draw("all-perfect")));
            field.Ending = AllPerfect.TitleDuration + .4;
            var turning = Draw("turning");
            field.Ending = AllPerfect.LaughStart - .9;
            var facing = Draw("facing");
            Assert.False(turning.SequenceEqual(facing));
            field.Ending = AllPerfect.LaughStart - .01;
            AssertSameScene(facing, Draw("waiting"));
            field.Ending = AllPerfect.LaughStart + .18;
            Assert.False(facing.SequenceEqual(Draw("laugh-start")));
            field.Ending = AllPerfect.LaughStart + 6.5;
            Assert.False(facing.SequenceEqual(Draw("laughing")));
            field.Ending = -1;
            field.Time = session.Time;
            host.MouseDown(new Point(400, 200), MouseButton.Left);
            host.MouseMove(new Point(620, 244));
            host.MouseUp(new Point(620, 244), MouseButton.Left);
            var rotated = Draw("rotated");
            Assert.False(overShoulder.SequenceEqual(rotated));
            host.MouseWheel(new Point(430, 210), new Vector(0, -9));
            Assert.False(rotated.SequenceEqual(Draw("full-body")));
            host.MouseDown(new Point(560, 240), MouseButton.Left);
            host.MouseMove(new Point(175, 290));
            host.MouseUp(new Point(175, 290), MouseButton.Left);
            host.MouseWheel(new Point(430, 210), new Vector(0, 6));
            var front = Draw("front-play");
            Assert.False(front.SequenceEqual(overShoulder));
            field.Layout = ViewLayout.Flat;
            Assert.True(flat.SequenceEqual(Draw("returned")));
            Assert.Equal(before, (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count));
            field.Layout = ViewLayout.ThirdPerson;
            field.Session = new PlaybackSession(chart, PlayMode.AutoPlay);
            Assert.False(field.HasHandMotion);
            field.Session = session;
            field.HandReplay = null;
            Assert.False(field.HasHandMotion);
        }
        finally { host.Close(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContactColorsFollowBothHandsAcrossTheWholeCenterSensor(bool showSensors)
    {
        _ = AvaloniaReady.Value;
        HandTrack Press(HandSide hand, double start) => new(hand, [
            new(start, default, [new HandContact("tip", InputChannel.Touch, default, .04)]),
            new(start + .4, default, [])]);
        var replay = new HandReplay([Press(HandSide.Left, 1), Press(HandSide.Right, 1.2)]);
        var session = new PlaybackSession(PreviewChart(), PlayMode.Algorithm, replay.Events);
        var view = new GameView { Layout = ViewLayout.Flat, Session = session, HandReplay = replay,
            ShowSensors = showSensors, ShowHandMarkers = false, ShowHandTrails = false };
        view.Measure(new Size(590, 590));
        view.Arrange(new Rect(0, 0, 590, 590));
        using var image = new RenderTargetBitmap(new PixelSize(590, 590));
        (int Red, int Blue) Sample(double time, int x)
        {
            session.Seek(time);
            view.Time = time;
            image.Render(view);
            var pixel = new byte[4];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { image.CopyPixels(new PixelRect(x, 295, 1, 1), pin.AddrOfPinnedObject(), 4, 4); }
            finally { pin.Free(); }
            return image.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? (pixel[2], pixel[0]) : (pixel[0], pixel[2]);
        }
        // C 的原始边界分两块，双手同时按下时整区应只分为一蓝一红两半。
        var idle = Sample(.9, 275);
        var blue = Sample(1.1, 275);
        var red = Sample(1.5, 275);
        // 底色要能辨认按下状态，同时给音符和轨道留出亮度差。
        Assert.InRange(blue.Blue - idle.Blue, 65, 110);
        Assert.InRange(red.Red - idle.Red, 65, 110);
        Assert.Equal(blue, Sample(1.3, 267));
        Assert.Equal(blue, Sample(1.3, 285));
        Assert.Equal(red, Sample(1.3, 305));
        Assert.Equal(red, Sample(1.3, 323));
        Assert.Equal(idle, Sample(1.7, 275));
        view.HighlightContacts = false;
        Assert.Equal(idle, Sample(1.3, 275));
    }

    [Fact]
    public void HandMarkersAndHighlightsRenderWithoutChangingReplayAndDisappearInAuto()
    {
        _ = AvaloniaReady.Value;
        var root = FindWorkspace();
        var directory = Path.Combine(root, "samples", "HandReplay");
        var chart = SimaiParser.LoadSong(directory).Charts.Single();
        var log = InputLog.Load(Path.Combine(directory, "hands.json"));
        var output = Path.Combine(root, "artifacts", "normal-planner-validation", "rendering");
        Directory.CreateDirectory(output);
        var skinPath = Path.Combine(root, ".reference", "MajdataPlay-Skins", "Light2-星鹿.zip");
        using var skin = File.Exists(skinPath) ? SkinLibrary.Load(skinPath) : null;
        byte[] Draw(PlaybackSession session, double time, SkinPack? pack, string name, bool markers, bool highlight, bool trails,
            int width = 650, int height = 650)
        {
            var before = (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count);
            var view = new GameView { Chart = session.Chart, Session = session, HandReplay = log.HandReplay, Time = time,
                Skin = pack, ShowHandMarkers = markers, HighlightContacts = highlight, ShowHandTrails = trails };
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
            bitmap.Render(view);
            using var bytes = new MemoryStream();
            bitmap.Save(bytes);
            File.WriteAllBytes(Path.Combine(output, name + ".png"), bytes.ToArray());
            Assert.Equal(before, (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count));
            return bytes.ToArray();
        }
        foreach (var pack in new[] { null, skin }.Distinct())
            foreach (var time in new[] { 1.02, 3.02, 4.02, 5.17, 7.02, 10.5 })
            {
                var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
                session.Advance(time);
                Draw(session, time, pack, $"sample-{pack?.Name ?? "vector"}-{time:F2}", true, true, false);
            }
        var paused = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        paused.Advance(3.02);
        var a = Draw(paused, 3.02, null, "paused", true, true, true);
        var b = Draw(paused, 3.02, null, "paused-again", true, true, true);
        Assert.Equal(a, b);
        Assert.False(a.SequenceEqual(Draw(paused, 3.02, null, "hidden", false, false, false)));
        foreach (var (width, height) in new[] { (480, 480), (1100, 1100), (1400, 900) })
            foreach (var time in new[] { 1.02, 3.02 })
            {
                var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
                session.Advance(time);
                Draw(session, time, skin, $"hand-scale-{width}x{height}-{time:F2}", true, true, true, width, height);
            }
        var auto = new PlaybackSession(chart, PlayMode.AutoPlay);
        auto.Advance(3.02);
        Assert.Equal(Draw(auto, 3.02, null, "auto-on", true, true, true), Draw(auto, 3.02, null, "auto-off", false, false, false));

        var official = Path.Combine(root, ".reference", "charts", "game-extracted", "21_BUDDiES", "011624_SQUAD-Phvntom-");
        var officialLog = Path.Combine(root, "artifacts", "hand-replay-validation", "squad-expert-hands.json");
        if (Directory.Exists(official) && File.Exists(officialLog))
        {
            chart = SimaiParser.LoadSong(official).Charts.Single(c => c.Difficulty == 4);
            log = InputLog.Load(officialLog);
            foreach (var time in new[] { 2.6, 10.85, 16.56, 19.3 })
            {
                var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
                session.Advance(time);
                Draw(session, time, skin, $"squad-{time:F2}", true, true, false);
            }
        }
    }

    private static string FindWorkspace()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src"))) directory = directory.Parent;
        return directory?.FullName ?? AppContext.BaseDirectory;
    }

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
