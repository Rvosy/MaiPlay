using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class MainWindowTests
{
    [AvaloniaFact]
    public void KeyboardControlsRespectEditorsAndRestoreWindowState()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        Assert.Equal("MaiPlay", window.Title);
        void Press(Key key, InputElement? source = null) => (source ?? window).RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent, Key = key
        });

        var rate = window.FindControl<ComboBox>("PlaybackRatePicker")!;
        Press(Key.Up);
        Assert.Equal(4, rate.SelectedIndex);
        Press(Key.Down);
        Assert.Equal(3, rate.SelectedIndex);
        var editor = new TextBox();
        window.FindControl<Grid>("MainPage")!.Children.Add(editor);
        Press(Key.Up, editor);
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

    [AvaloniaFact]
    public async Task ButtonVolumeIsIndependentAndSavedForExistingProfiles()
    {
        using var profile = new DesktopProfile();
        File.WriteAllText(profile.SettingsPath, """{"SoundVolume":0}""");
        var window = profile.Window;
        await window.InitializeAsync([]);
        var slider = window.FindControl<Slider>("ButtonSlider")!;
        var preview = window.FindControl<Button>("PreviewButtonStrike")!;
        Assert.Equal(40, slider.Value);
        Assert.True(preview.IsEnabled);
        Assert.False(window.FindControl<Button>("PreviewSoundButton")!.IsEnabled);
        slider.Value = 0;
        Assert.False(preview.IsEnabled);
        slider.Value = 67;
        window.FindControl<Button>("CloseSettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var settings = AppSettings.Load();
        Assert.Equal(.67, settings.ButtonVolume);
        Assert.Equal(0, settings.SoundVolume);
    }

    [AvaloniaFact]
    public async Task OldSoundVolumeSeedsIndependentNoteBreakAndSlideControls()
    {
        using var profile = new DesktopProfile();
        File.WriteAllText(profile.SettingsPath, """{"SoundVolume":0.6}""");
        var window = profile.Window;
        await window.InitializeAsync([]);
        var note = window.FindControl<Slider>("SoundSlider")!;
        var hit = window.FindControl<Slider>("BreakSlider")!;
        var slide = window.FindControl<Slider>("SlideSlider")!;
        var extra = window.FindControl<Slider>("BreakSlideSlider")!;
        Assert.Equal(60, note.Value);
        Assert.Equal(60, hit.Value);
        Assert.Equal(30, slide.Value);
        Assert.Equal(30, extra.Value);
        hit.Value = 45;
        slide.Value = 80;
        extra.Value = 0;
        Assert.True(window.FindControl<Button>("PreviewSlideButton")!.IsEnabled);
        Assert.False(window.FindControl<Button>("PreviewBreakSlideButton")!.IsEnabled);
        var enabled = window.FindControl<CheckBox>("SoundToggle")!;
        enabled.IsChecked = false;
        Assert.False(window.FindControl<Button>("PreviewBreakButton")!.IsEnabled);
        enabled.IsChecked = true;
        Assert.True(window.FindControl<Button>("PreviewBreakButton")!.IsEnabled);
        window.FindControl<Button>("CloseSettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = AppSettings.Load();
        Assert.Equal(.6, saved.SoundVolume);
        Assert.Equal(.45, saved.BreakVolume);
        Assert.Equal(.8, saved.SlideVolume);
        Assert.Equal(0, saved.BreakSlideVolume);
    }

    [AvaloniaFact]
    public async Task MinimumSizeMainPageAndSettingsPagesRemainUsable()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        await window.InitializeAsync([]);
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
                window.FindControl<CheckBox>("OpeningPracticeToggle")!, window.FindControl<NumericUpDown>("OpeningPracticeInput")!,
                window.FindControl<CheckBox>("HandTrailToggle")!, window.FindControl<CheckBox>("CelebrationToggle")!],
            [window.FindControl<Slider>("MusicSlider")!, window.FindControl<Slider>("SoundSlider")!, window.FindControl<CheckBox>("SoundToggle")!,
                window.FindControl<Slider>("BreakSlider")!, window.FindControl<Slider>("SlideSlider")!,
                window.FindControl<Slider>("BreakSlideSlider")!, window.FindControl<Button>("PreviewBreakSlideButton")!,
                window.FindControl<Slider>("ButtonSlider")!, window.FindControl<Button>("PreviewButtonStrike")!,
                window.FindControl<NumericUpDown>("VisualOffsetInput")!],
            [window.FindControl<ComboBox>("ModePicker")!, window.FindControl<TextBlock>("InputLogHint")!,
                window.FindControl<TextBlock>("InputHistoryText")!, window.FindControl<TextBlock>("ResultDetails")!,
                window.FindControl<TextBlock>("SlideProgressText")!]
        };
        var host = profile.ShowPage();
        void Draw(string name)
        {
            host.UpdateLayout();
            Assert.Equal(new Size(960, 720), page.Bounds.Size);
            using var bitmap = new RenderTargetBitmap(new PixelSize(960, 720));
            bitmap.Render(host);
            Frames.Save(bitmap, "layout/" + name);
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
        AssertVisible(window.FindControl<TextBlock>("SideSongTitle")!);
        var score = window.FindControl<ScorePanel>("Score")!;
        foreach (var name in new[] { "CriticalPerfectText", "PerfectText", "GreatText", "GoodText", "MissText", "NoteProgressText" })
            AssertVisible(score.FindControl<TextBlock>(name)!);
        AssertVisible(window.FindControl<Button>("FullscreenButton")!);
        field.Chart = SimaiParser.ParseChart("(120){4}1,2,E", first: 1);
        Draw("playback-overlay-960x720.png");
        var flat = window.FindControl<Button>("FlatButton")!;
        var thirdPerson = window.FindControl<Button>("ThirdPersonButton")!;
        AssertVisible(thirdPerson);
        AssertVisible(window.FindControl<Button>("FirstPersonButton")!);
        AssertVisible(window.FindControl<Button>("DualButton")!);
        var replay = InputLog.Load(Path.Combine(TestFiles.Sample("HandReplay"), "hands.json")).HandReplay!;
        field.HandReplay = replay;
        field.Session = new PlaybackSession(field.Chart, PlayMode.Algorithm, replay.Events);
        thirdPerson.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Draw("third-person-960x720.png");
        AssertVisible(flat);
        AssertVisible(thirdPerson);
        Assert.Equal(ViewLayout.ThirdPerson, field.Layout);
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

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewRequiresItsOwnHandLogAndLeavesSavedSettingsAlone(bool available)
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        var sample = TestFiles.Sample("HandReplay");
        var input = Path.Combine(sample, available ? "hands.json" : "missing.json");
        await window.InitializeAsync([sample, "--difficulty", "4", "--input", input,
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
        profile.Close();
        Assert.False(File.Exists(profile.SettingsPath));
    }

    [AvaloniaFact]
    public async Task SidebarFollowsDifficultyAndClearsPreviousSongMetadata()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        var folder = profile.Directory.CreateSubdirectory("Tempo");
        File.WriteAllText(Path.Combine(folder.FullName, "maidata.txt"), """
            &title=Tempo
            &artist=MaiPlay
            &des=默认谱师
            &lv_4=12+
            &lv_5=12.8
            &inote_4=(120)1,E
            &des_5=BEYOND THE MEMORiES
            &inote_5=(88.8)1,(180)2,E
            """);
        File.Copy(Path.Combine(AppSettings.DefaultSkinPath, "TapSkins", "tap.png"),
            Path.Combine(folder.FullName, "jacket.png"));
        await window.InitializeAsync([folder.FullName]);
        var host = profile.ShowPage();
        var rating = window.FindControl<ScorePanel>("Score")!.FindControl<TextBlock>("RatingText")!;
        string? Text(string name) => window.FindControl<TextBlock>(name)!.Text;
        var image = window.FindControl<Image>("SongCover")!;
        var panel = window.FindControl<Border>("SongPanel")!;
        var title = window.FindControl<TextBlock>("SideSongTitle")!;
        var designer = window.FindControl<TextBlock>("DesignerText")!;
        var field = window.FindControl<GameView>("Playfield")!;
        var cover = Assert.IsType<Bitmap>(image.Source);
        Assert.Same(cover, field.Cover);
        Assert.Equal("BEYOND THE MEMORiES", Text("DesignerText"));
        Assert.Equal("88.8–180", Text("BpmText"));
        Assert.Equal("276 / 288", rating.Text);
        foreach (var view in new[] { "DualButton", "FlatButton", "ThirdPersonButton", "FirstPersonButton" })
        {
            window.FindControl<Button>(view)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            Assert.True(image.IsEffectivelyVisible);
            Assert.Equal(panel.Bounds.Width - panel.BorderThickness.Left, image.Bounds.Width);
            Assert.Equal(image.Bounds.Width, image.Bounds.Height);
            Assert.True(title.IsEffectivelyVisible);
            Assert.True(title.TranslatePoint(default, image)!.Value.Y >= image.Bounds.Height);
            Assert.True(designer.TranslatePoint(default, title)!.Value.Y >= title.Bounds.Height);
            Assert.True(window.FindControl<TextBlock>("BpmText")!.IsEffectivelyVisible);
            Assert.Same(cover, image.Source);
        }
        var scroll = window.FindControl<ScrollViewer>("SongScroll")!;
        scroll.ScrollToEnd();
        host.UpdateLayout();
        var progress = window.FindControl<ScorePanel>("Score")!.FindControl<TextBlock>("NoteProgressText")!;
        Assert.True(scroll.Offset.Y > 0);
        Assert.InRange(progress.TranslatePoint(default, scroll)!.Value.Y, 0, scroll.Bounds.Height - progress.Bounds.Height);
        window.FindControl<ComboBox>("DifficultyPicker")!.SelectedIndex = 0;
        Assert.Equal("默认谱师", Text("DesignerText"));
        Assert.False(rating.IsVisible);
        Assert.Equal("120", Text("BpmText"));
        Assert.Same(cover, image.Source);
        var other = Path.Combine(profile.Directory.FullName, "maidata.txt");
        File.WriteAllText(other, "(160)2,E");
        await window.InitializeAsync([other]);
        Assert.Equal(0, scroll.Offset.Y);
        Assert.Null(image.Source);
        Assert.False(image.IsVisible);
        Assert.Null(field.Cover);
        Assert.True(window.FindControl<PathIcon>("CoverPlaceholder")!.IsVisible);
        Assert.Equal("—", Text("DesignerText"));
        Assert.Equal("160", Text("BpmText"));
    }

    [AvaloniaFact]
    public async Task ChartMirrorPickerReplansFromTheOriginalAndClearsOldHands()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        var path = Path.Combine(profile.Directory.FullName, "maidata.txt");
        File.WriteAllText(path, "&title=Mirror\n&inote_5=(120)1,2,E\n&inote_6=(120)8,7,E");
        await window.InitializeAsync([path]);
        var field = window.FindControl<GameView>("Playfield")!;
        var picker = window.FindControl<ComboBox>("MirrorPicker")!;
        var calculate = window.FindControl<Button>("GeneratePlanButton")!;
        var original = field.Chart;
        Assert.Equal(0, picker.SelectedIndex);
        picker.SelectedIndex = 1;
        var vertical = field.Chart!;
        Assert.Equal(4, vertical.Notes[0].StartPosition);
        await CalculateAsync(calculate);
        Assert.True(field.HasHandMotion);
        Assert.Same(vertical, field.Session!.Chart);
        Assert.Equal("AP+", window.FindControl<TextBlock>("PlanApText")!.Text);
        Assert.Equal("2 / 2", window.FindControl<TextBlock>("PlanCriticalPerfectText")!.Text);
        Assert.Contains(field.HandReplay!.Events, e => e.IsDown && e.Area == "4" && e.Channel == InputChannel.Button);
        var verticalReplay = field.HandReplay;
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
        picker.SelectedIndex = 1;
        Assert.False(field.HasHandMotion);
        await CalculateAsync(calculate);
        Assert.Same(verticalReplay, field.HandReplay);
        await CalculateAsync(calculate);
        Assert.NotSame(verticalReplay, field.HandReplay);
        var recalculated = field.HandReplay;
        window.FindControl<Button>("ClearInputButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(field.HasHandMotion);
        await CalculateAsync(calculate);
        Assert.NotNull(field.HandReplay);
        Assert.NotSame(recalculated, field.HandReplay);
    }

    [AvaloniaFact]
    public async Task AlgorithmWorkspaceWaitsForExplicitCalculationAndKeepsItsView()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        var chart = Environment.GetEnvironmentVariable("MAIPLAY_TEST_CHART");
        await window.InitializeAsync(chart is null ? [] : [chart]);
        var host = profile.ShowPage(1220, 820);
        var field = window.FindControl<GameView>("Playfield")!;
        Assert.Equal(PlayMode.Algorithm, field.Session?.Mode);
        Assert.False(field.HasHandMotion);
        Assert.Equal(ViewLayout.Dual, field.Layout);
        if (chart is null) Assert.Equal(14, field.Chart?.Notes.Count);
        else Assert.True(field.Chart?.Notes.Count > 0);
        Assert.Equal("Light2-星鹿", field.Skin?.Name);
        Assert.True(window.FindControl<Button>("PreviewSoundButton")!.IsEnabled);
        var calculate = window.FindControl<Button>("GeneratePlanButton")!;
        Assert.True(calculate.IsEnabled);
        Assert.Equal("计算手顺", calculate.Content);
        Assert.False(window.FindControl<Button>("PlayButton")!.IsEnabled);
        void Draw(string name)
        {
            host.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(new PixelSize(1220, 820));
            bitmap.Render(host);
            Assert.Null(field.RenderFailure);
            Frames.Save(bitmap, $"third-person/{name}.png");
        }
        Draw("idle");
        Assert.Equal(240, field.Camera.SidebarWidth);
        Assert.True(window.FindControl<StackPanel>("SideTitle")!.IsVisible);
        Assert.Equal(window.FindControl<TextBlock>("SongTitle")!.Text, window.FindControl<TextBlock>("SideSongTitle")!.Text);
        calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("取消计算", calculate.Content);
        calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(field.HasHandMotion);
        Assert.Equal("计算手顺", calculate.Content);
        await CalculateAsync(calculate);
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
            if (chart is null)
            {
                var practice = Assert.IsType<OpeningPractice>(field.Practice);
                Assert.Equal(practice.Start, timeline.ViewStart, 6);
                Assert.Equal(timeline.ViewStart, field.Time);
                Assert.Contains(field.Buttons!.Presses, press => press.Time < 0);
            }
            var span = timeline.ViewEnd - timeline.ViewStart;
            var target = timeline.ViewStart + span * .49;
            var point = timeline.TranslatePoint(new Point(8 + (timeline.Bounds.Width - 16) * .49, 16), host)!.Value;
            host.MouseDown(point, MouseButton.Left);
            host.MouseUp(point, MouseButton.Left);
            Assert.InRange(Math.Abs(field.Time - target), 0, span / (timeline.Bounds.Width - 16));
        }
        var preview = chart is null ? "workspace" : "dense";
        Draw(preview);
        var insetPortrait = window.FindControl<CheckBox>("InsetPortraitToggle")!;
        var session = field.Session;
        var timeBeforeToggle = field.Time;
        var gloves = window.FindControl<CheckBox>("GlovesToggle")!;
        var adjust = window.FindControl<CheckBox>("AdjustGlovesToggle")!;
        Assert.True(field.Camera.AdjustGloves);
        adjust.IsChecked = false;
        Assert.False(field.Camera.AdjustGloves);
        Assert.False(AppSettings.Load().Camera.AdjustGloves);
        gloves.IsChecked = false;
        Assert.False(adjust.IsEnabled);
        Assert.False(field.Camera.Gloves);
        Assert.False(AppSettings.Load().Camera.Gloves);
        gloves.IsChecked = true;
        Assert.True(adjust.IsEnabled);
        Assert.False(adjust.IsChecked);
        adjust.IsChecked = true;
        Assert.True(AppSettings.Load().Camera.AdjustGloves);
        Assert.True(field.Camera.Gloves);
        Assert.True(AppSettings.Load().Camera.Gloves);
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
        Assert.Equal(field.Cover != null, window.FindControl<StackPanel>("SideTitle")!.IsVisible);
        Draw(preview + "-flat");
    }

    [AvaloniaFact]
    public async Task OpeningControlsChangeThePreRollWithoutReplanningOrSeekingMidSong()
    {
        using var profile = new DesktopProfile();
        var window = profile.Window;
        var song = TestFiles.Sample("HandReplay");
        await window.InitializeAsync([song, "--input", Path.Combine(song, "hands.json")]);
        var host = profile.ShowPage();
        var field = window.FindControl<GameView>("Playfield")!;
        var replay = field.HandReplay;
        var toggle = window.FindControl<CheckBox>("OpeningPracticeToggle")!;
        var duration = window.FindControl<NumericUpDown>("OpeningPracticeInput")!;
        var celebration = window.FindControl<CheckBox>("CelebrationToggle")!;
        void Click(string name) => window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("SettingsButton");
        toggle.IsChecked = false;
        host.UpdateLayout();
        Assert.False(duration.IsEnabled);
        Assert.True(field.ShowEndingTaps);
        Click("CloseSettingsButton");
        Assert.False(AppSettings.Load().OpeningPracticeEnabled);
        bool ready = window.FindControl<Button>("PlayButton")!.IsEnabled;
        if (ready) Assert.Null(field.Practice);
        Click("SettingsButton");
        toggle.IsChecked = true;
        duration.Value = 2.5m;
        celebration.IsChecked = false;
        Assert.False(field.ShowEndingTaps);
        Click("CloseSettingsButton");
        Assert.Equal(2.5m, AppSettings.Load().OpeningPracticeSeconds);
        Assert.Same(replay, field.HandReplay);
        if (!ready) return;
        var practice = Assert.IsType<OpeningPractice>(field.Practice);
        Assert.InRange(practice.End - practice.Start, .5, 2.500001);
        Assert.Equal(practice.Start, field.Time, 6);
        Click("NextFrameButton");
        var paused = field.Time;
        Click("SettingsButton");
        duration.Value = 5;
        Click("CloseSettingsButton");
        Assert.Equal(paused, field.Time);
        Click("RestartButton");
        Assert.True(field.Time < practice.Start);
    }

    private static async Task CalculateAsync(Button calculate)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChange(object? sender, AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property == ContentControl.ContentProperty && !Equals(calculate.Content, "取消计算"))
                finished.TrySetResult();
        }

        calculate.PropertyChanged += OnChange;
        try
        {
            calculate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Equals(calculate.Content, "取消计算")) await finished.Task;
        }
        finally { calculate.PropertyChanged -= OnChange; }
    }
}
