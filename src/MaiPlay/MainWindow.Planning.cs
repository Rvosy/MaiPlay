using Avalonia.Controls;
using Avalonia.Interactivity;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay;

public sealed partial class MainWindow
{
    private bool NeedsPlan => _session?.Mode == PlayMode.Algorithm && GeneratedPlan == null && _inputLog == null;

    private void CancelPlanning()
    {
        _planning?.Cancel();
        _planning = null;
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
        if (_session is null || _planning != null || _loading ||
            DifficultyPicker.SelectedItem is not DifficultyChoice choice) return;
        Pause();
        var chart = _session.Chart;
        using var cancellation = new CancellationTokenSource();
        _planning = cancellation;
        UpdateTransport();
        ClearError();
        try
        {
            // 只在切回同一份谱面后点击「计算手顺」时复用。重新计算始终运行求解器。
            var cached = _generated == null && _inputLog == null ? choice.Plans.GetValueOrDefault(chart) : null;
            var generated = cached ?? await Task.Run(() =>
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
            choice.Plans[chart] = generated;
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
        if (_session != null && DifficultyPicker.SelectedItem is DifficultyChoice choice)
            choice.Plans.Remove(_session.Chart);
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
}
