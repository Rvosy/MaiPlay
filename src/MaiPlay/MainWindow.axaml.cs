using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MaiPlay.Audio;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly AudioPlayer _audio;
    private readonly AudioPlayer _laugh = new();
    private static readonly string LaughPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Laugh.ogg");
    private readonly System.Diagnostics.Stopwatch _ending = new();
    private double? _endingAt;
    private readonly SoundEffects _sounds = new();
    private bool _framePending;
    private PlaybackSession? _session;
    private SkinPack? _skin;
    private string? _musicPath;
    private InputLog? _inputLog;
    private string? _sessionLogPath;
    private sealed record GeneratedPlayback(HandPlan Plan, EndingCelebration? Celebration);
    private GeneratedPlayback? _generated;
    private HandPlan? GeneratedPlan => _generated?.Plan;
    private CancellationTokenSource? _planning;
    private bool _closed;
    private bool _preview;
    private readonly string? _windowTitle;
    private (InputLog Input, string Name)? _previewSource;
    private readonly HashSet<Key> _heldFrameKeys = [];
    private WindowState _windowStateBeforeFullscreen;
    private bool _ready, _loading, _audioReady, _wasPlaying;

    public MainWindow()
    {
        _audio = new AudioPlayer(_sounds);
        InitializeComponent();
        _windowTitle = Title;
        Playfield.Camera = _settings.Camera;
        SongPanel.SizeChanged += (_, e) => Playfield.Camera.SidebarWidth = e.NewSize.Width;
        Playfield.CameraChanged += SaveSettings;
        FollowPicker.SelectedIndex = (int)Playfield.Camera.Follow;
        PortraitToggle.IsChecked = Playfield.Camera.Portrait;
        InsetPortraitToggle.IsChecked = Playfield.Camera.InsetPortrait;
        HideCabinetToggle.IsChecked = Playfield.Camera.HideCabinet;
        RefreshView();
        MainPage.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        MainPage.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
                await LoadSongAsync(path);
        });
        Progress.ScrubStarted += Pause;
        Progress.SeekRequested += Seek;
        _audio.PlaybackFailed += e => Dispatcher.UIThread.Post(() => AudioFailure(e));
        _sounds.PlaybackFailed += e => Dispatcher.UIThread.Post(() => ShowError($"音效设备错误：{e.Message}"));
        Opened += async (_, _) => await InitializeAsync(Environment.GetCommandLineArgs().Skip(1).ToArray());
        Closed += (_, _) => { _closed = true; _planning?.Cancel(); SaveSettings(); SetCover(null); _sounds.Dispose(); _laugh.Dispose(); _audio.Dispose(); _skin?.Dispose(); };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _heldFrameKeys.Remove(e.Key), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _heldFrameKeys.Clear();
    }

    internal async Task InitializeAsync(string[] arguments)
    {
        MusicSlider.Value = Math.Clamp(_settings.MusicVolume, 0, 1) * 100;
        SoundSlider.Value = Math.Clamp(_settings.SoundVolume, 0, 1) * 100;
        VisualOffsetInput.Value = _settings.VisualOffsetMs;
        SoundToggle.IsChecked = _settings.SoundEnabled;
        TapSpeedInput.Value = (decimal)Math.Clamp(_settings.TapSpeed, .25, 20);
        TouchSpeedInput.Value = (decimal)Math.Clamp(_settings.TouchSpeed, .25, 20);
        SensorToggle.IsChecked = _settings.ShowSensors;
        Playfield.ShowSensors = _settings.ShowSensors;
        ContactHighlightToggle.IsChecked = Playfield.HighlightContacts = _settings.HighlightContacts;
        HandMarkerToggle.IsChecked = Playfield.ShowHandMarkers = _settings.ShowHandMarkers;
        HandTrailToggle.IsChecked = Playfield.ShowHandTrails = _settings.ShowHandTrails;
        CelebrationToggle.IsChecked = _settings.CelebrateEnding;
        _ready = true;
        ApplyVolumes();
        ApplySpeeds();
        var startupWarnings = new List<string>();
        LoadDefaultAssets(startupWarnings);
        string? songArgument = null;
        int? difficultyArgument = null;
        double? previewAt = null;
        string? previewName = null;
        string? inputPath = null;
        for (var i = 0; i < arguments.Length; i++)
        {
            if (arguments[i] == "--input" && i + 1 < arguments.Length) inputPath = arguments[++i];
            else if (arguments[i] == "--preview-name" && i + 1 < arguments.Length) previewName = arguments[++i];
            else if (arguments[i] == "--preview-at")
            {
                _preview = true;
                if (i + 1 < arguments.Length && double.TryParse(arguments[++i], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds))
                    previewAt = seconds;
                else startupWarnings.Add("--preview-at 需要以秒为单位的播放位置。");
            }
            else if (arguments[i] == "--difficulty" && i + 1 < arguments.Length)
            {
                if (int.TryParse(arguments[++i], out var difficulty) && difficulty is >= 1 and <= 7) difficultyArgument = difficulty;
                else startupWarnings.Add("--difficulty 需要 1～7 的难度编号。");
            }
            else if (!arguments[i].StartsWith('-') && songArgument is null) songArgument = arguments[i];
        }
        if (!_preview) inputPath ??= _settings.InputLogPath;
        if (inputPath is not null)
        {
            try
            {
                var input = await ReadInputAsync(inputPath);
                if (_closed) return;
                if (_preview && input.HandReplay is null) throw new InvalidDataException("验收日志没有手部轨迹。");
                _inputLog = input;
                _settings.InputLogPath = inputPath;
            }
            catch (Exception e) { startupWarnings.Add($"输入日志无法读取：{e.Message}"); }
        }
        // A/B 预览必须使用指定手顺，不读取用户上次的日志。
        var path = _preview ? songArgument : songArgument ?? _settings.LastSong;
        var exists = File.Exists(path) || Directory.Exists(path);
        if (_preview && (previewAt is null || _inputLog is null || !exists))
        {
            if (inputPath is null) startupWarnings.Add("验收预览需要 --input 指定手顺日志。");
            if (!exists) startupWarnings.Add($"验收谱面不存在：{songArgument}");
            ShowError(string.Join("\n", startupWarnings));
            UpdateTransport();
            return;
        }
        RefreshInputHint();
        if (exists) await LoadSongAsync(path!, difficultyArgument);
        else await LoadSongAsync(Path.Combine(AppContext.BaseDirectory, "samples", "HandReplay", "maidata.txt"));
        if (previewAt is { } time && _session is not null)
        {
            if (_inputLog?.HandReplay is not null)
            {
                _previewSource = (_inputLog, previewName ?? "输入回放");
                Title = $"{_windowTitle} · {_previewSource.Value.Name}";
            }
            Seek(time);
            Progress.FocusPreview();
        }
        if (startupWarnings.Count > 0) ShowError(string.Join("\n", startupWarnings));
    }

    private static Bitmap? LoadCover(string directory)
    {
        foreach (var name in new[] { "jacket", "cover", "bg" })
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg" })
            {
                var path = Path.Combine(directory, name + extension);
                if (!File.Exists(path)) continue;
                try
                {
                    using var file = File.OpenRead(path);
                    return Bitmap.DecodeToWidth(file, 512);
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"无法加载封面 {path}: {ex}"); }
            }
        return null;
    }

    // 侧栏和机台副屏共用曲绘，切换到 2D 或释放三维场景不影响侧栏。
    private void SetCover(Bitmap? cover)
    {
        var previous = SongCover.Source as Bitmap;
        SongCover.Source = Playfield.Cover = cover;
        CoverPlaceholder.IsVisible = cover is null;
        previous?.Dispose();
    }

    private static void ShowMetadata(TextBlock field, string? value)
    {
        field.Text = string.IsNullOrWhiteSpace(value) ? "—" : value;
        ToolTip.SetTip(field, value);
    }

    private async Task LoadSongAsync(string path, int? difficulty = null)
    {
        if (_loading) return;
        CancelPlanning();
        _loading = true;
        Pause();
        UpdateTransport();
        ClearError();
        try
        {
            var source = path;
            var song = await Task.Run(() =>
            {
                if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    source = SongArchive.Import(path, Path.Combine(AppSettings.DataDirectory, "ImportedSongs"));
                return SimaiParser.LoadSong(source);
            });
            var choices = song.Charts.Select(x => new DifficultyChoice(x)).ToArray();
            var selected = difficulty is { } number
                ? choices.FirstOrDefault(x => x.Chart.Difficulty == number) ?? throw new InvalidDataException($"谱面没有难度 {number}。")
                : choices.LastOrDefault(x => x.Chart.Difficulty <= 5) ?? choices.LastOrDefault();
            if (_closed) return;
            _musicPath = song.AudioPath;
            SetCover(LoadCover(song.Directory));
            SongTitle.Text = song.Title;
            SongSubtitle.Text = song.Artist;
            ToolTip.SetTip(SongTitle, song.ChartPath);
            MirrorPicker.SelectedIndex = 0;
            DifficultyPicker.ItemsSource = choices;
            DifficultyPicker.SelectedItem = selected;
            _settings.LastSong = source;
            ConfigureChart();
            SaveSettings();
        }
        catch (Exception e) { ShowError($"无法打开谱面：{e.Message}"); return; }
        finally { _loading = false; UpdateTransport(); }
    }

    private void ConfigureChart()
    {
        if (DifficultyPicker.SelectedItem is not DifficultyChoice choice) return;
        var chart = choice.ForMirror((ChartMirror)MirrorPicker.SelectedIndex);
        if (_previewSource is { } preview)
        {
            // 预览手顺只匹配启动时的谱面。换谱后清除预览，切换播放模式则保留对照。
            if (chart != _session?.Chart && ReferenceEquals(_inputLog, preview.Input))
            {
                _inputLog = null;
                _settings.InputLogPath = null;
            }
            if (!ReferenceEquals(_inputLog, preview.Input))
            {
                _previewSource = null;
                Title = _windowTitle;
            }
        }
        CancelPlanning();
        if (GeneratedPlan?.Chart != chart) _generated = null;
        Pause();
        Playfield.Chart = chart;
        _session = CreateSession(chart);
        Playfield.WaitingForPlan = NeedsPlan;
        RefreshView();
        Playfield.Time = 0;
        ShowMetadata(DesignerText, chart.Designer);
        ShowMetadata(BpmText, chart.BpmRange switch
        {
            (var min, var max) when min != max => FormattableString.Invariant($"{min:0.###}–{max:0.###}"),
            (var bpm, _) => FormattableString.Invariant($"{bpm:0.###}"),
            null => null
        });
        ToolTip.SetTip(DifficultyPicker, $"{chart.Notes.Count} 个音符 · {FormatTime(chart.Duration)} · {chart.Designer}");
        _audioReady = false;
        ClearError();
        if (_musicPath != null)
        {
            try
            {
                if (!NeedsPlan)
                {
                    _sounds.Schedule(_session.Advance(_session.FinishTime));
                    _session.Reset();
                }
                _audio.Load(_musicPath, _session.FinishTime + .8, LeadIn());
                _audioReady = true;
            }
            catch (Exception e) { ShowError(e.Message); }
        }
        UpdateFrame(_audioReady ? _audio.StartPosition : 0);
        Progress.SetRange(_audioReady ? _audio.StartPosition : 0, _audioReady ? _audio.Duration : chart.Duration);
        var issues = _session.Mode == PlayMode.Algorithm && GeneratedPlan is { } plan
            ? plan.Gaps.Select(g => new PlanIssue(g.NoteId, g.Time, $"未解 · {g.Reason}"))
                .Concat(plan.Errors.Where(e => !plan.Gaps.Any(g => g.NoteId == e.Note.Id))
                    .Select(e => new PlanIssue(e.Note.Id, e.Note.Kind == NoteKind.Slide ? e.Note.SlideStartTime : e.Note.Time,
                        $"{e.Note.Kind} · {JudgementDisplay.Label(e.Grade)}"))).OrderBy(i => i.Time).ToArray()
            : [];
        PlanIssuePicker.ItemsSource = issues;
        PlanIssuePicker.SelectedIndex = -1;
        PlanIssuePicker.IsVisible = issues.Length > 0;
        PlanIssuePicker.PlaceholderText = $"问题音符  ·  {issues.Length}";
        Progress.SetIssues(issues.Select(i => i.Time).ToArray());
        RefreshInputHint();
        UpdateTransport();
    }

    private void QueueFrame()
    {
        if (_framePending || _closed) return;
        _framePending = true;
        RequestAnimationFrame(_ =>
        {
            _framePending = false;
            if (_closed) return;
            Tick();
            if (_wasPlaying || _ending.IsRunning) QueueFrame();
        });
    }

    internal static double DisplayTime(double position, double rate, decimal offsetMs, double start, double end)
        => Math.Clamp(position + (double)offsetMs * rate / 1000, start, end);

    private void Tick()
    {
        if (_session == null || !_audioReady) return;
        var playing = _audio.IsPlaying;
        if (playing || _wasPlaying)
        {
            var time = playing
                ? DisplayTime(_audio.FramePosition, _audio.PlaybackRate, _settings.VisualOffsetMs, _audio.StartPosition, _audio.Duration)
                : _audio.Position;
            var events = _session.Advance(time);
            _endingAt ??= AllPerfect.Schedule(_session, events);
            if (time >= _endingAt)
            {
                _endingAt = null;
                _ending.Restart();
            }
            UpdateFrame(time);
            if (!playing) UpdateTransport();
        }
        _wasPlaying = playing;
        if (!_ending.IsRunning) return;
        var elapsed = _ending.Elapsed.TotalSeconds;
        var animate = Playfield.Layout is (ViewLayout.ThirdPerson or ViewLayout.Dual) && Playfield.HasHandMotion;
        if (animate && Playfield.Ending < AllPerfect.SoundStart && elapsed >= AllPerfect.SoundStart && _sounds.Enabled)
        {
            try
            {
                _laugh.Load(LaughPath);
                _laugh.MusicVolume = _sounds.Volume;
                _laugh.Play();
            }
            catch (Exception ex) { ShowError($"无法播放笑声：{ex.Message}"); }
        }
        Playfield.Ending = elapsed;
        Playfield.InvalidateVisual();
        if (elapsed >= (animate ? AllPerfect.LaughStart + PlayerModel.LaughDuration : AllPerfect.TitleDuration))
            StopEnding();
    }

    private void StopEnding()
    {
        _endingAt = null;
        if (!_ending.IsRunning) return;
        _ending.Reset();
        _laugh.Dispose();
        Playfield.Ending = -1;
        Playfield.InvalidateVisual();
    }

    private void UpdateFrame(double time)
    {
        Playfield.Time = time;
        Playfield.InvalidateVisual();
        NoteProgressText.Text = $"{(_session?.Completed ?? 0) + (_session?.Missed ?? 0)} / {_session?.Chart.Notes.Count ?? 0} NOTES";
        NoteProgress.Maximum = Math.Max(1, _session?.Chart.Notes.Count ?? 0);
        NoteProgress.Value = (_session?.Completed ?? 0) + (_session?.Missed ?? 0);
        DxScoreText.Text = $"{_session?.DXScore ?? 0} / {_session?.MaximumDXScore ?? 0}";
        RatingText.Text = _session is { } ratingSession && decimal.TryParse(ratingSession.Chart.Level,
            System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var constant)
            ? $"{RatingCalculator.Calculate(constant, ratingSession.Achievement.Percentage)} / {RatingCalculator.Calculate(constant, 101)}"
            : null;
        RatingText.IsVisible = RatingText.Text != null;
        AchievementText.Text = _session?.Achievement.DisplayText ?? "—";
        PlayfieldTiming.Text = $"FAST {_session?.FastCount ?? 0} · LATE {_session?.LateCount ?? 0}";
        int Count(JudgementFamily family) => _session is null ? 0 : Enum.GetValues<AchievementGrade>()
            .Where(x => JudgementDisplay.Family(x) == family).Sum(x => _session.GradeCounts[(int)x]);
        CriticalPerfectText.Text = Count(JudgementFamily.CriticalPerfect).ToString();
        PerfectText.Text = Count(JudgementFamily.Perfect).ToString();
        GreatText.Text = Count(JudgementFamily.Great).ToString();
        GoodText.Text = Count(JudgementFamily.Good).ToString();
        MissText.Text = Count(JudgementFamily.Miss).ToString();
        var duration = _audioReady ? _audio.Duration : _session?.Chart.Duration ?? 0;
        Progress.SetTime(time);
        TimeText.Text = $"{FormatTime(time, true)} / {FormatTime(duration)}";
    }

    private void Play_Click(object? sender, RoutedEventArgs e)
    {
        if (NeedsPlan || !_audioReady || _session == null || _loading || _planning != null || SettingsPanel.IsVisible) return;
        try
        {
            if (_audio.IsPlaying) Pause();
            else
            {
                if (_audio.Position >= _audio.Duration) Restart(false);
                var display = DisplayTime(_audio.Position, _audio.PlaybackRate, _settings.VisualOffsetMs, _audio.StartPosition, _audio.Duration);
                if (display < _session.Time) _session.Seek(display);
                _audio.Play();
                _wasPlaying = true;
                QueueFrame();
            }
            UpdateTransport();
        }
        catch (Exception ex) { AudioFailure(ex); }
    }

    private void Pause()
    {
        StopEnding();
        var wasPlaying = _audio.IsPlaying;
        _audio.Pause();
        if (wasPlaying && _session != null && _audioReady)
        {
            if (_session.Time > _audio.Position) _session.Seek(_audio.Position);
            else _session.Advance(_audio.Position);
            UpdateFrame(_audio.Position);
        }
        _wasPlaying = false;
        UpdateTransport();
    }

    private void Restart_Click(object? sender, RoutedEventArgs e)
    {
        if (!RestartButton.IsEnabled) return;
        try { Restart(_audio.IsPlaying); }
        catch (Exception ex) { AudioFailure(ex); }
    }

    private void Seek(double time)
    {
        if (NeedsPlan || !_audioReady || _session is null || _loading || _planning != null) return;
        try
        {
            Pause();
            _audio.Seek(time);
            _session.Seek(_audio.Position);
            UpdateFrame(_audio.Position);
            UpdateTransport();
        }
        catch (Exception ex) { AudioFailure(ex); }
    }

    private void PreviousFrame_Click(object? sender, RoutedEventArgs e) => StepFrame(-1);
    private void NextFrame_Click(object? sender, RoutedEventArgs e) => StepFrame(1);

    private void StepFrame(int direction)
    {
        if (!_audioReady || _session is null || _loading || _planning != null || SettingsPanel.IsVisible) return;
        Pause();
        Seek(_audio.Position + direction / 60d);
    }

    private void PlaybackRate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || PlaybackRatePicker.SelectedItem is not ComboBoxItem { Tag: string value }) return;
        try
        {
            var resume = _audio.IsPlaying;
            Pause();
            _audio.PlaybackRate = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            if (resume) Play_Click(this, new());
            UpdateTransport();
        }
        catch (Exception ex) { AudioFailure(ex); }
    }
    private void FitTimeline_Click(object? sender, RoutedEventArgs e) => Progress.Fit();
    private void PlanIssue_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (PlanIssuePicker.SelectedItem is not PlanIssue issue) return;
        Seek(issue.Time - 1);
        ToolTip.SetTip(PlanIssuePicker, issue.ToString());
        PlanIssuePicker.SelectedIndex = -1;
    }
    private sealed record PlanIssue(int NoteId, double Time, string Reason)
    {
        public override string ToString() => $"{Time:F3}s · #{NoteId} · {Reason}";
    }

    private void Restart(bool play)
    {
        StopEnding();
        if (!_audioReady) return;
        _session?.Reset();
        var leadIn = LeadIn();
        if (Math.Abs(_audio.StartPosition + leadIn) > .0001)
        {
            _audio.Load(_musicPath!, _session!.FinishTime + .8, leadIn);
            Progress.SetRange(_audio.StartPosition, _audio.Duration);
            if (play) _audio.Play();
        }
        else _audio.Restart(play);
        _wasPlaying = play;
        if (play) QueueFrame();
        UpdateFrame(_audio.StartPosition);
        UpdateTransport();
    }

    private double LeadIn() => _session?.Chart.Notes.Count > 0
        ? Math.Max(0, .3 - _session.Chart.Notes.Min(n => NoteMotion.AppearTime(n, _settings.TapSpeed, _settings.TouchSpeed)))
        : 0;

    private void UpdateTransport()
    {
        if (!_ready) return;
        PlayButton.IsEnabled = RestartButton.IsEnabled = _audioReady && !_loading && _planning is null;
        PreviousFrameButton.IsEnabled = NextFrameButton.IsEnabled = PlayButton.IsEnabled;
        ModePicker.IsEnabled = DifficultyPicker.IsEnabled = LoadInputButton.IsEnabled = ClearInputButton.IsEnabled = !_loading;
        MirrorPicker.IsEnabled = !_loading && _session != null;
        PlaybackRatePicker.IsEnabled = !_loading && _planning is null;
        Progress.IsEnabled = _audioReady && !_loading && _planning is null;
        OpenMusicButton.IsVisible = _session != null && !_audioReady && !_loading;
        GeneratePlanButton.IsEnabled = !_loading && _session != null;
        GeneratePlanButton.Content = _planning != null ? "取消计算"
            : GeneratedPlan != null ? "重新计算" : "计算手顺";
        if (NeedsPlan)
        {
            PlayButton.IsEnabled = RestartButton.IsEnabled = false;
            PreviousFrameButton.IsEnabled = NextFrameButton.IsEnabled = Progress.IsEnabled = false;
        }
        PlayButton.Content = OperatingSystem.IsWindows()
            ? (_audio.IsPlaying ? "\uE769" : "\uE768")
            : (_audio.IsPlaying ? "Ⅱ" : "▶");
        var action = _audio.IsPlaying ? "暂停" : "播放";
        AutomationProperties.SetName(PlayButton, action);
        ToolTip.SetTip(PlayButton, $"{action} · 空格");
        ModeLabel.Text = _loading ? "读取中" : _planning != null ? "计算中" : NeedsPlan ? "待计算"
            : ModePicker.SelectedIndex == 0 ? "Auto Play" : _inputLog == null ? "算法游玩" : _previewSource?.Name ?? "输入回放";
    }

    private void Fullscreen_Click(object? sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _windowStateBeforeFullscreen;
            FullscreenButton.Content = OperatingSystem.IsWindows() ? "\uE740" : "⛶";
        }
        else
        {
            _windowStateBeforeFullscreen = WindowState;
            WindowState = WindowState.FullScreen;
            FullscreenButton.Content = OperatingSystem.IsWindows() ? "\uE73F" : "↙";
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 || (e.Key == Key.Escape && WindowState == WindowState.FullScreen))
        {
            Fullscreen_Click(this, new());
            e.Handled = true;
            return;
        }
        if (SettingsPanel.IsVisible)
        {
            if (e.Key == Key.Escape) { CloseSettings_Click(this, new()); e.Handled = true; }
            return;
        }
        if (e.Source is TextBox or ComboBox or ComboBoxItem or NumericUpDown || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Left or Key.Right)
        {
            var frames = _heldFrameKeys.Add(e.Key) ? 1 : 3;
            StepFrame((e.Key == Key.Left ? -1 : 1) * frames);
            e.Handled = true;
        }
        if (e.Key is Key.Up or Key.Down && PlaybackRatePicker.IsEnabled)
        {
            PlaybackRatePicker.SelectedIndex = Math.Clamp(PlaybackRatePicker.SelectedIndex + (e.Key == Key.Up ? 1 : -1),
                0, PlaybackRatePicker.ItemCount - 1);
            e.Handled = true;
        }
        if (e.Key == Key.Space) { Play_Click(this, new()); e.Handled = true; }
        if (e.Key == Key.R) { Restart_Click(this, new()); e.Handled = true; }
        if (e.Key == Key.OemComma) { StepFrame(-1); e.Handled = true; }
        if (e.Key == Key.OemPeriod) { StepFrame(1); e.Handled = true; }
    }

    private bool NeedsPlan => _session?.Mode == PlayMode.Algorithm && GeneratedPlan == null && _inputLog == null;

    private void CancelPlanning()
    {
        _planning?.Cancel();
        _planning = null;
    }

    private void Difficulty_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loading) return;
        ConfigureChart();
    }

    private void Mirror_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || MirrorPicker.SelectedIndex < 0) return;
        // 输入日志记录的是实际触区，换方向后不能沿用。换歌时由加载流程统一配置。
        _inputLog = null;
        _settings.InputLogPath = null;
        if (_loading) return;
        ConfigureChart();
        SaveSettings();
    }

    private void Mode_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loading) return;
        ConfigureChart();
    }

    private void Settings_Click(object? sender, RoutedEventArgs e)
    {
        Pause();
        RefreshDiagnostics();
        SettingsPanel.IsVisible = true;
        MainPage.IsEnabled = false;
        CloseSettingsButton.Focus();
    }

    private void CloseSettings_Click(object? sender, RoutedEventArgs e)
    {
        _sounds.StopPreview();
        SettingsPanel.IsVisible = false;
        MainPage.IsEnabled = true;
        SaveSettings();
        SettingsButton.Focus();
    }

    private void Sensors_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.ShowSensors = SensorToggle.IsChecked == true;
        Playfield.ShowSensors = _settings.ShowSensors;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private PlaybackSession CreateSession(Chart chart)
    {
        var algorithm = ModePicker.SelectedIndex == 1;
        var celebration = algorithm && _settings.CelebrateEnding ? _generated?.Celebration : null;
        var replay = celebration?.Replay ?? GeneratedPlan?.Replay;
        var inputs = replay?.Events ?? _inputLog?.Events;
        var session = new PlaybackSession(chart, algorithm ? PlayMode.Algorithm : PlayMode.AutoPlay, inputs);
        Playfield.Session = session;
        Playfield.HandReplay = replay ?? _inputLog?.HandReplay;
        Playfield.Buttons = inputs == null ? null : new ButtonMotion(inputs);
        if (algorithm) Progress.SetStrokes(GeneratedPlan?.Strokes, _inputLog?.HandReplay, celebration?.Beats);
        else Progress.SetStrokes(null);
        return session;
    }

    private void Celebration_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.CelebrateEnding = CelebrationToggle.IsChecked == true;
        SaveSettings();
        if (_generated?.Celebration == null || _session?.Mode != PlayMode.Algorithm) return;
        _session = CreateSession(_session.Chart);
        _session.Seek(Playfield.Time);
        UpdateFrame(Playfield.Time);
        RefreshDiagnostics();
    }

    private void HandDisplay_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.HighlightContacts = Playfield.HighlightContacts = ContactHighlightToggle.IsChecked == true;
        _settings.ShowHandMarkers = Playfield.ShowHandMarkers = HandMarkerToggle.IsChecked == true;
        _settings.ShowHandTrails = Playfield.ShowHandTrails = HandTrailToggle.IsChecked == true;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Camera_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Playfield.Camera.Follow = (HeadFollow)FollowPicker.SelectedIndex;
        Playfield.Camera.Portrait = PortraitToggle.IsChecked == true;
        Playfield.Camera.InsetPortrait = InsetPortraitToggle.IsChecked == true;
        Playfield.Camera.HideCabinet = HideCabinetToggle.IsChecked == true;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Shoulder_Click(object? sender, RoutedEventArgs e)
    {
        Playfield.Camera.Reset();
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Side_Click(object? sender, RoutedEventArgs e) => SetOrbit(-1.46f, .15f, 14, -.4f);
    private void Above_Click(object? sender, RoutedEventArgs e) => SetOrbit(-.18f, 1.24f, 16, -.4f);
    private void Wide_Click(object? sender, RoutedEventArgs e) => SetOrbit(-.65f, .19f, 33, -.8f);

    private void SetOrbit(float yaw, float pitch, float distance, float height)
    {
        Playfield.Camera.Reset(yaw, pitch, distance);
        Playfield.Camera.Y = height;
        Playfield.InvalidateVisual();
        SaveSettings();
    }

    private void Flat_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.Flat);
    private void FirstPerson_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.FirstPerson);
    private void ThirdPerson_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.ThirdPerson);
    private void Dual_Click(object? sender, RoutedEventArgs e) => SetView(ViewLayout.Dual);

    private void SetView(ViewLayout layout)
    {
        if (_settings.Layout == layout) return;
        StopEnding();
        _settings.Layout = layout;
        RefreshView();
        SaveSettings();
    }

    private void RefreshView()
    {
        Playfield.Layout = _settings.Layout;
        SideTitle.IsVisible = _settings.Layout is ViewLayout.FirstPerson or ViewLayout.Dual;
        Grid.SetRow(SongMetadata, SideTitle.IsVisible ? 1 : 0);
        Grid.SetColumn(SongMetadata, SideTitle.IsVisible ? 0 : 1);
        FlatButton.Classes.Set("selected", _settings.Layout == ViewLayout.Flat);
        FirstPersonButton.Classes.Set("selected", _settings.Layout == ViewLayout.FirstPerson);
        ThirdPersonButton.Classes.Set("selected", _settings.Layout == ViewLayout.ThirdPerson);
        DualButton.Classes.Set("selected", _settings.Layout == ViewLayout.Dual);
        Playfield.InvalidateVisual();
    }

    private async void GeneratePlan_Click(object? sender, RoutedEventArgs e)
    {
        if (_planning != null)
        {
            CancelPlanning();
            UpdateTransport();
        }
        else await GeneratePlanAsync();
    }

    private async Task GeneratePlanAsync()
    {
        if (_session is null || _planning != null || _loading) return;
        Pause();
        var chart = _session.Chart;
        using var cancellation = new CancellationTokenSource();
        _planning = cancellation;
        UpdateTransport();
        ClearError();
        try
        {
            var generated = await Task.Run(() =>
            {
                var result = HumanPlanner.Plan(chart, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                var celebration = EndingCelebration.Create(result, cancellation.Token);
                var replay = celebration?.Replay ?? result.Replay;
                if (replay.Hands.Count > 0) PlayerMotion.ForReplay(replay);
                return new GeneratedPlayback(result, celebration);
            }, cancellation.Token);
            if (_closed || _planning != cancellation || cancellation.IsCancellationRequested || _session?.Chart != chart) return;
            _planning = null;
            _generated = generated;
            var plan = generated.Plan;
            _inputLog = null;
            _settings.InputLogPath = null;
            if (ModePicker.SelectedIndex != 1) ModePicker.SelectedIndex = 1;
            else ConfigureChart();
            SaveSettings();
            var movementWarning = plan.Diagnostics is { Movement.SatisfiesMotionConstraints: false } diagnostics
                ? $"运动检查未通过：{diagnostics.Movement.Collisions.Count} 处接触碰撞、{diagnostics.Movement.SpeedLimitViolations} 处超速。" : "";
            if (_audioReady && movementWarning.Length > 0) ShowError(movementWarning);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_closed && !cancellation.IsCancellationRequested && _session?.Chart == chart)
                ShowError($"手顺求解失败：{ex.Message}");
        }
        finally
        {
            if (_planning == cancellation) _planning = null;
            if (!_closed) UpdateTransport();
        }
    }

    private async Task<InputLog> ReadInputAsync(string path)
    {
        _loading = true;
        UpdateTransport();
        try
        {
            return await Task.Run(() =>
            {
                var input = InputLog.Load(path);
                if (input.HandReplay is { } replay) PlayerMotion.ForReplay(replay);
                return input;
            });
        }
        finally
        {
            _loading = false;
            if (!_closed) UpdateTransport();
        }
    }

    private async void LoadInputLog_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFile("加载时间戳输入日志", "JSON", ["*.json"]);
        if (path is null || _closed || _loading) return;
        CancelPlanning();
        Pause();
        try
        {
            var input = await ReadInputAsync(path);
            if (_closed) return;
            _generated = null;
            _inputLog = input;
            // 换歌或重启默认回到原谱，镜像下手动加载的日志只在当前会话生效。
            _sessionLogPath = path;
            _settings.InputLogPath = MirrorPicker.SelectedIndex == 0 ? path : null;
            if (ModePicker.SelectedIndex != 1) ModePicker.SelectedIndex = 1;
            else ConfigureChart();
            RefreshDiagnostics();
            SaveSettings();
        }
        catch (Exception ex) { ShowError($"无法加载输入日志：{ex.Message}"); }
    }

    private void ClearInputLog_Click(object? sender, RoutedEventArgs e)
    {
        _generated = null;
        _inputLog = null;
        _settings.InputLogPath = null;
        RefreshInputHint();
        ConfigureChart();
        RefreshDiagnostics();
        SaveSettings();
    }

    private void RefreshInputHint()
    {
        var algorithm = ModePicker.SelectedIndex == 1;
        PlanSummary.IsVisible = algorithm && GeneratedPlan != null;
        if (GeneratedPlan is { } plan)
        {
            PlanApText.Text = plan.IsApPlus ? "AP+" : plan.IsAp ? "AP" : "—";
            PlanCriticalPerfectText.Text = $"{plan.CriticalPerfectCount} / {plan.Chart.Notes.Count}";
            PlanGaps.Text = plan.Gaps.Count.ToString();
        }
        var logPath = _inputLog == null ? null : _sessionLogPath ?? _settings.InputLogPath;
        InputLogHint.Text = GeneratedPlan is { } generated
            ? $"{generated.Strokes.Count} 个动作  ·  {generated.Achievement:F4}%"
            : _inputLog is null ? "—" : $"{Path.GetFileName(logPath)}  ·  {_inputLog.Events.Count} 条输入";
        ToolTip.SetTip(InputLogHint, logPath);
    }

    private void RefreshDiagnostics()
    {
        InputHistoryText.Text = _session?.InputHistory.Count > 0
            ? string.Join("\n", _session.InputHistory.TakeLast(8).Select(x =>
                $"{x.Time:F4}s  {x.Channel} {x.Area} {(x.IsDown ? "ON" : "OFF")}  {x.Source}"))
            : "尚无输入";
        ResultDetails.Text = _session?.LastEvent is { } result
            ? $"#{result.Note.Id} {result.Note.Kind} · {JudgementDisplay.Label(result.Grade)} {JudgementDisplay.Timing(result)}\n" +
              $"判定 {result.Time:F4}s · {result.TimingKind}" +
              (result.DifferenceSeconds is { } diff ? $" · 偏差 {diff * 1000:+0.00;-0.00;0.00} ms" : "") +
              (string.IsNullOrEmpty(result.Reason) ? "" : $"\n{result.Reason}")
            : "尚无判定";
        SlideProgressText.Text = _session?.SlideTrace.Count > 0
            ? string.Join("\n", _session.SlideTrace.TakeLast(6).Select(x =>
                $"{x.Time:F4}s #{x.NoteId} 段{x.Segment + 1} 路{x.Branch + 1} 剩余{x.RemainingAreas} {x.Reason}"))
            : "尚无 Slide 进度";
    }

    private async void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFolder("选择含 maidata.txt 与音乐的歌曲目录");
        if (path != null) await LoadSongAsync(path);
    }

    private async void OpenChart_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFile("打开 Simai 谱面或歌曲 ZIP", "Simai", ["*.txt", "*.zip"]);
        if (path != null) await LoadSongAsync(path);
    }

    private async void OpenMusic_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFile("选择歌曲音乐", "音频", ["*.mp3", "*.ogg", "*.wav", "*.flac"]);
        if (path == null) return;
        _musicPath = path;
        ConfigureChart();
    }

    private void PreviewSound_Click(object? sender, RoutedEventArgs e)
    {
        try { _sounds.PreviewTap(); }
        catch (Exception ex) { ShowError($"试听失败：{ex.Message}"); }
    }

    internal void LoadDefaultAssets(List<string> warnings)
    {
        var path = AppSettings.AssetDirectory("Light2-星鹿");
        var sfx = AppSettings.AssetDirectory("SFX");
        try
        {
            _skin = SkinLibrary.Load(path);
            Playfield.Skin = _skin;
            warnings.AddRange(_skin.Warnings);
        }
        catch (Exception e)
        {
            warnings.Add($"无法读取皮肤 {path}：{e.Message}");
        }
        try
        {
            var missing = _sounds.LoadDirectory(sfx);
            if (missing.Count > 0) warnings.Add($"缺失音效已静音：{string.Join("、", missing)}");
        }
        catch (Exception e)
        {
            warnings.Add($"无法读取音效：{e.Message}");
        }
        try { _sounds.LoadMistakeLaugh(LaughPath); }
        catch (Exception e) { warnings.Add($"无法读取失误笑声：{e.Message}"); }
        RefreshPreview();
    }

    private void RefreshPreview() =>
        PreviewSoundButton.IsEnabled = _sounds.CanPreview && _sounds.Enabled && _sounds.Volume > 0;

    private void Volume_Changed(object? sender, RangeBaseValueChangedEventArgs e) { if (_ready) ApplyVolumes(); }
    private void SoundEnabled_Changed(object? sender, RoutedEventArgs e) { if (_ready) ApplyVolumes(); }

    private void VisualOffset_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_ready) _settings.VisualOffsetMs = VisualOffsetInput.Value ?? 0;
    }

    private void Speed_Changed(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (!_ready) return;
        ApplySpeeds();
        SaveSettings();
    }

    private void ApplySpeeds()
    {
        _settings.TapSpeed = (double)(TapSpeedInput.Value ?? 7.5m);
        _settings.TouchSpeed = (double)(TouchSpeedInput.Value ?? 7.5m);
        Playfield.TapSpeed = _settings.TapSpeed;
        Playfield.TouchSpeed = _settings.TouchSpeed;
        Playfield.InvalidateVisual();
    }

    private void ApplyVolumes()
    {
        _settings.MusicVolume = MusicSlider.Value / 100;
        _settings.SoundVolume = SoundSlider.Value / 100;
        _settings.SoundEnabled = SoundToggle.IsChecked == true;
        _audio.MusicVolume = (float)_settings.MusicVolume;
        _sounds.Volume = (float)_settings.SoundVolume;
        _sounds.Enabled = _settings.SoundEnabled;
        MusicLevel.Text = $"{MusicSlider.Value:0}%";
        SoundLevel.Text = $"{SoundSlider.Value:0}%";
        RefreshPreview();
    }

    private async Task<string?> PickFolder(string title)
    {
        var selected = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false });
        return selected.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickFile(string title, string type, string[] patterns)
    {
        var selected = await StorageProvider.OpenFilePickerAsync(new()
        { Title = title, AllowMultiple = false, FileTypeFilter = [new FilePickerFileType(type) { Patterns = patterns }] });
        return selected.FirstOrDefault()?.TryGetLocalPath();
    }

    private void AudioFailure(Exception ex)
    {
        Pause();
        _audioReady = false;
        UpdateTransport();
        ShowError($"音频播放失败：{ex.Message}");
    }

    private void ShowError(string message)
    {
        SettingsStatus.Text = message;
        SettingsStatus.IsVisible = ErrorIndicator.IsVisible = true;
        ToolTip.SetTip(ErrorIndicator, message);
        AutomationProperties.SetName(ErrorIndicator, message);
    }

    private void ClearError() => SettingsStatus.IsVisible = ErrorIndicator.IsVisible = false;

    private void SaveSettings()
    {
        // 同时打开多个对照窗口时，预览参数不能覆盖日常配置。
        if (_preview) return;
        try { _settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { ShowError($"设置无法保存：{e.Message}"); }
    }

    private static string FormatTime(double time, bool precise = false)
        => $"{(time < 0 ? "−" : "")}{(int)Math.Abs(time) / 60:00}:" +
           (Math.Abs(time) % 60).ToString(precise ? "00.000" : "00.0", System.Globalization.CultureInfo.InvariantCulture);
    private sealed class DifficultyChoice(Chart chart)
    {
        public Chart Chart { get; } = chart;
        private ChartMirror _mirror;
        private Chart _active = chart;

        // 切换模式或应用计算结果会重新配置会话，须复用计算手顺时的谱面实例。
        public Chart ForMirror(ChartMirror mirror)
        {
            if (mirror != _mirror)
            {
                _active = Chart.Mirror(mirror);
                _mirror = mirror;
            }
            return _active;
        }

        public override string ToString() => $"{Chart.DifficultyName}  ·  {Chart.Level}";
    }
}
