using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay;

public sealed partial class MainWindow
{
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
            if (_endingAt is { } title && time < title && Playfield.ShowEndingTaps)
                Playfield.Ending = time - title;
            if (time >= _endingAt)
            {
                _endingAt = null;
                if (Playfield.ShowEndingTaps)
                {
                    try { _sounds.PlayCelebration(AllPerfect.Taps.Buttons.Presses); }
                    catch (Exception ex) { ShowError($"无法播放庆祝拍键声：{ex.Message}"); }
                }
                _ending.Restart();
            }
            UpdateFrame(time);
            if (!playing) UpdateTransport();
        }
        _wasPlaying = playing;
        if (!_ending.IsRunning) return;
        var elapsed = _ending.Elapsed.TotalSeconds;
        var animate = Playfield.Layout is (ViewLayout.ThirdPerson or ViewLayout.Dual) && Playfield.HasHandMotion;
        var laughStart = AllPerfect.LaughStart(Playfield.ShowEndingTaps);
        var soundStart = laughStart + PlayerModel.Attack;
        if (animate && Playfield.Ending < soundStart && elapsed >= soundStart && _sounds.Enabled)
        {
            try
            {
                _laugh.Load(LaughPath);
                _laugh.MusicVolume = _sounds.NoteVolume;
                _laugh.Play();
            }
            catch (Exception ex) { ShowError($"无法播放笑声：{ex.Message}"); }
        }
        Playfield.Ending = elapsed;
        if (WindowState != WindowState.Minimized) Playfield.InvalidateVisual();
        var duration = animate ? laughStart + PlayerModel.LaughDuration : AllPerfect.TitleDuration;
        if (elapsed >= duration)
            StopEnding();
    }

    private void StopEnding()
    {
        _endingAt = null;
        if (!_ending.IsRunning && Playfield.Ending == -1) return;
        _ending.Reset();
        _sounds.StopCelebration();
        _laugh.Dispose();
        Playfield.Ending = -1;
        Playfield.InvalidateVisual();
    }

    private void UpdateFrame(double time)
    {
        Playfield.Time = time;
        // 最小化期间照常推进音频与判定。失焦但仍能看到的窗口保持正常刷新。
        if (WindowState == WindowState.Minimized) return;
        Playfield.InvalidateVisual();
        if (_session != null) Score.Update(_session);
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
        _session!.Reset();
        if (Playfield.HasHandMotion && Playfield.OpeningChanged)
        {
            Playfield.PrepareReplay(_inputLog?.Events ?? Playfield.HandReplay!.Events);
            _sounds.ScheduleReplay(_session, Playfield.Buttons!.Presses);
        }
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

    private double LeadIn()
    {
        if (_session?.Chart.Notes.Count is not > 0) return 0;
        var first = _session.Chart.Notes.Min(n => NoteMotion.AppearTime(n, _settings.TapSpeed, _settings.TouchSpeed));
        var start = Math.Min(first - .3, Playfield.Practice?.Start ?? 0);
        return Math.Max(0, -start);
    }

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

    private void AudioFailure(Exception ex)
    {
        Pause();
        _audioReady = false;
        UpdateTransport();
        ShowError($"音频播放失败：{ex.Message}");
    }

    private static string FormatTime(double time, bool precise = false)
        => $"{(time < 0 ? "−" : "")}{(int)Math.Abs(time) / 60:00}:" +
           (Math.Abs(time) % 60).ToString(precise ? "00.000" : "00.0", System.Globalization.CultureInfo.InvariantCulture);
}
