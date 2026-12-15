using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        GlovesToggle.IsChecked = Playfield.Camera.Gloves;
        AdjustGlovesToggle.IsChecked = Playfield.Camera.AdjustGloves;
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
        Closed += (_, _) =>
        {
            _closed = true;
            _planning?.Cancel();
            SaveSettings();
            SetCover(null);
            _sounds.Dispose();
            _laugh.Dispose();
            _audio.Dispose();
            _skin?.Dispose();
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _heldFrameKeys.Remove(e.Key), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _heldFrameKeys.Clear();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty && change.OldValue is WindowState.Minimized && !_closed)
                UpdateFrame(Playfield.Time);
        };
    }

    internal async Task InitializeAsync(string[] arguments)
    {
        MusicSlider.Value = Math.Clamp(_settings.MusicVolume, 0, 1) * 100;
        ButtonSlider.Value = Math.Clamp(_settings.ButtonVolume, 0, 1) * 100;
        SoundSlider.Value = Math.Clamp(_settings.SoundVolume, 0, 1) * 100;
        BreakSlider.Value = Math.Clamp(_settings.BreakVolume, 0, 1) * 100;
        SlideSlider.Value = Math.Clamp(_settings.SlideVolume, 0, 1) * 100;
        BreakSlideSlider.Value = Math.Clamp(_settings.BreakSlideVolume, 0, 1) * 100;
        VisualOffsetInput.Value = _settings.VisualOffsetMs;
        SoundToggle.IsChecked = _settings.SoundEnabled;
        TapSpeedInput.Value = (decimal)Math.Clamp(_settings.TapSpeed, .25, 20);
        TouchSpeedInput.Value = (decimal)Math.Clamp(_settings.TouchSpeed, .25, 20);
        SensorToggle.IsChecked = _settings.ShowSensors;
        Playfield.ShowSensors = _settings.ShowSensors;
        ContactHighlightToggle.IsChecked = Playfield.HighlightContacts = _settings.HighlightContacts;
        HandMarkerToggle.IsChecked = Playfield.ShowHandMarkers = _settings.ShowHandMarkers;
        HandTrailToggle.IsChecked = Playfield.ShowHandTrails = _settings.ShowHandTrails;
        OpeningPracticeToggle.IsChecked = _settings.OpeningPracticeEnabled;
        OpeningPracticeInput.Value = Math.Max(1, _settings.OpeningPracticeSeconds);
        ApplyOpeningPractice();
        CelebrationToggle.IsChecked = Playfield.CelebrateEnding = _settings.CelebrateEnding;
        _ready = true;
        ApplyVolumes();
        ApplySpeeds();
        var startupWarnings = new List<string>();
        if (_settings.LoadWarning is { } warning) startupWarnings.Add(warning);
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

    private void ShowError(string message)
    {
        SettingsStatus.Text = message;
        SettingsStatus.IsVisible = ErrorIndicator.IsVisible = true;
        ToolTip.SetTip(ErrorIndicator, message);
        AutomationProperties.SetName(ErrorIndicator, message);
    }

    private void ClearError() => SettingsStatus.IsVisible = ErrorIndicator.IsVisible = false;
}
