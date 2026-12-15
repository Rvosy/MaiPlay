using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay;

public sealed partial class MainWindow
{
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

    // 侧栏、圆屏和机台副屏共用曲绘，切换视角时保留，换歌或关闭窗口时释放。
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
            SongScroll.ScrollToHome();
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
                if (!NeedsPlan) _sounds.ScheduleReplay(_session, Playfield.Buttons?.Presses ?? []);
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

    private PlaybackSession CreateSession(Chart chart)
    {
        var algorithm = ModePicker.SelectedIndex == 1;
        var celebration = algorithm && _settings.CelebrateEnding ? _generated?.Celebration : null;
        var replay = celebration?.Replay ?? GeneratedPlan?.Replay;
        var inputs = replay?.Events ?? _inputLog?.Events;
        var session = new PlaybackSession(chart, algorithm ? PlayMode.Algorithm : PlayMode.AutoPlay, inputs);
        Playfield.Session = session;
        Playfield.HandReplay = replay ?? _inputLog?.HandReplay;
        Playfield.PrepareReplay(inputs);
        if (algorithm) Progress.SetStrokes(GeneratedPlan?.Strokes, _inputLog?.HandReplay, celebration?.Beats);
        else Progress.SetStrokes(null);
        return session;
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

    private sealed class DifficultyChoice(Chart chart)
    {
        public Chart Chart { get; } = chart;
        private readonly Dictionary<ChartMirror, Chart> _charts = new();
        public Dictionary<Chart, GeneratedPlayback> Plans { get; } = new(ReferenceEqualityComparer.Instance);

        // 切换模式或应用计算结果会重新配置会话，须复用计算手顺时的谱面实例。
        public Chart ForMirror(ChartMirror mirror)
        {
            if (!_charts.TryGetValue(mirror, out var active))
                _charts.Add(mirror, active = Chart.Mirror(mirror));
            return active;
        }

        public override string ToString() => $"{Chart.DifficultyName}  ·  {Chart.Level}";
    }
}
