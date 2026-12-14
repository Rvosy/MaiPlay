using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>左键拖动定位，滚轮缩放，右键拖动平移可见区间。</summary>
public sealed class SeekTimeline : Control
{
    private double _start, _end = 1, _viewStart, _viewEnd = 1, _time, _dragTime;
    private static readonly IBrush Track = Brush.Parse("#33363E");
    private static readonly Pen Left = new(Brush.Parse("#71B9FD"), 12), Right = new(Brush.Parse("#FF879E"), 12);
    private static readonly Pen Issue = new(Brush.Parse("#FF4F55"), 2);
    private static readonly Pen CursorLine = new(Brushes.White, 1.5);
    private (HandSide Hand, double Start, double End)[] _strokes = [];
    private StreamGeometry? _leftLane, _rightLane;
    private double _laneWidth;
    public void SetStrokes(IReadOnlyList<PlannedStroke>? strokes, HandReplay? replay = null,
        IEnumerable<(HandSide Hand, double Start, double End)>? extra = null)
    {
        _strokes = strokes?.Select(s => (s.Hand, s.Start, s.End)).ToArray() ??
            (replay is null ? [] : ContactSpans(replay).ToArray());
        if (extra != null) _strokes = [.. _strokes, .. extra];
        _laneWidth = 0;
        InvalidateVisual();
    }

    // 外部手顺只有连续轨迹。直接画接触到释放的区间，避免把一次扫动拆成多次点按。
    internal static IEnumerable<(HandSide Hand, double Start, double End)> ContactSpans(HandReplay replay)
    {
        foreach (var hand in replay.Hands)
        {
            double? start = null;
            foreach (var frame in replay.TrackFor(hand)!.Frames)
            {
                if (frame.Contacts.Count != 0) start ??= frame.Time;
                else if (start is { } from)
                {
                    yield return (hand, from, frame.Time);
                    start = null;
                }
            }
        }
    }

    private bool _scrubbing, _panning;
    private double _panX, _panStart;
    private IReadOnlyList<double> _issues = [];
    public event Action? ScrubStarted;
    public event Action<double>? SeekRequested;
    public double ViewStart => _viewStart;
    public double ViewEnd => _viewEnd;
    private double Span => _viewEnd - _viewStart;
    private double TrackWidth => Math.Max(1, Bounds.Width - 16);
    private double X(double time) => 8 + (time - _viewStart) / Span * TrackWidth;
    private double At(double x) => Math.Clamp(_viewStart + (x - 8) / TrackWidth * Span, _start, _end);

    public SeekTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void SetRange(double start, double end)
    {
        _start = start;
        _end = Math.Max(end, start + .001);
        Fit();
    }

    public void SetTime(double time) { _time = time; InvalidateVisual(); }
    public void SetIssues(IReadOnlyList<double> issues) { _issues = issues; InvalidateVisual(); }
    internal void FocusPreview() => SetView(_time - 1, Math.Min(12, _end - _start));
    public void Fit() => SetView(_start, _end - _start);
    public void Zoom(double factor) => ZoomAt(factor, Math.Clamp(_time, _viewStart, _viewEnd));

    private void ZoomAt(double factor, double anchor)
    {
        var ratio = Math.Clamp((anchor - _viewStart) / Span, 0, 1);
        var span = Math.Clamp(Span * factor, Math.Min(2, _end - _start), _end - _start);
        SetView(anchor - ratio * span, span);
    }

    private void SetView(double start, double span)
    {
        _viewStart = Math.Clamp(start, _start, Math.Max(_start, _end - span));
        _viewEnd = _viewStart + span;
        _laneWidth = 0;
        InvalidateVisual();
    }

    // 播放时只有游标移动。缩放、平移、窗口尺寸或手顺变化时再生成两条轨道。
    private void BuildLanes(double width)
    {
        _leftLane = new();
        _rightLane = new();
        using var left = _leftLane.Open();
        using var right = _rightLane.Open();
        foreach (var stroke in _strokes)
        {
            if (stroke.End < _viewStart || stroke.Start > _viewEnd) continue;
            var x = X(Math.Max(stroke.Start, _viewStart));
            var endX = X(Math.Min(stroke.End, _viewEnd));
            var (lane, y) = stroke.Hand == HandSide.Left ? (left, 12) : (right, 31);
            lane.BeginFigure(new(x, y), false);
            lane.LineTo(new(Math.Max(x + 1.6, endX), y));
            lane.EndFigure(false);
        }
        _laneWidth = width;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, Bounds.WithX(0).WithY(0));
        var width = TrackWidth;
        context.DrawRectangle(Track, null, new(8, 5, width, 14), 3, 3);
        context.DrawRectangle(Track, null, new(8, 24, width, 14), 3, 3);
        if (_strokes.Length > 0)
        {
            if (_laneWidth != width) BuildLanes(width);
            context.DrawGeometry(null, Left, _leftLane!);
            context.DrawGeometry(null, Right, _rightLane!);
        }
        foreach (var issue in _issues.Where(t => t >= _viewStart && t <= _viewEnd))
        {
            context.DrawLine(Issue, new(X(issue), 1), new(X(issue), 41));
            context.DrawEllipse(Issue.Brush, null, new(X(issue), 4), 3.5, 3.5);
        }
        var time = _scrubbing ? _dragTime : _time;
        if (time >= _viewStart && time <= _viewEnd)
        {
            var x = X(time);
            context.DrawLine(CursorLine, new(x, 0), new(x, 42));
            context.DrawRectangle(Brushes.White, null, new(x - 4, 0, 8, 6), 2, 2);
        }
        Label(context, $"{(_viewStart == 0 ? 0 : _viewStart):F1}s", 8, 42);
        var end = Text($"{_viewEnd:F1}s");
        context.DrawText(end, new(Math.Max(8, Bounds.Width - end.Width - 8), 42));
        if (_scrubbing) Label(context, $"{time:F3}s", Math.Clamp(X(time) - 28, 8, Math.Max(8, Bounds.Width - 70)), 42);
    }

    private static FormattedText Text(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI"), 11, Brush.Parse("#A8AFBB"));
    private static void Label(DrawingContext context, string text, double x, double y) => context.DrawText(Text(text), new(x, y));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
        {
            _scrubbing = true;
            ScrubStarted?.Invoke();
            _dragTime = At(point.Position.X);
        }
        else if (point.Properties.IsRightButtonPressed)
        {
            _panning = true;
            _panX = point.Position.X;
            _panStart = _viewStart;
        }
        else return;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_scrubbing) { _dragTime = At(e.GetPosition(this).X); InvalidateVisual(); }
        if (_panning) SetView(_panStart - (e.GetPosition(this).X - _panX) / TrackWidth * Span, Span);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var seek = _scrubbing;
        var time = At(e.GetPosition(this).X);
        _scrubbing = _panning = false;
        e.Pointer.Capture(null);
        if (seek) SeekRequested?.Invoke(time);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _scrubbing = _panning = false;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_scrubbing || _panning) return;
        ZoomAt(Math.Pow(.8, e.Delta.Y), At(e.GetPosition(this).X));
        e.Handled = true;
    }
}
