using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Media;
using MaiPlay.Core;
using MaiPlay.Skins;

namespace MaiPlay.Rendering;

/// <summary>Draws the current audio-clock instant; never advances chart time itself.</summary>
public sealed partial class GameView : Control
{
    public Chart? Chart { get; set; }
    public PlaybackSession? Session { get; set; }
    internal double Ending { get; set; } = -1;
    public double Time { get; set; }
    public SkinPack? Skin { get; set; }
    public double TapSpeed { get; set; } = 7.5;
    public double TouchSpeed { get; set; } = 7.5;
    public bool ShowSensors { get; set; }
    public bool HighlightContacts { get; set; } = true;
    public bool ShowHandMarkers { get; set; } = true;
    public bool ShowHandTrails { get; set; } = true;
    public HandReplay? HandReplay
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            _motion = value is { Hands.Count: > 0 } ? PlayerMotion.ForReplay(value) : null;
        }
    }
    internal IImage? Cover { get => _scene.Cover; set => _scene.Cover = value; }
    public ViewLayout Layout
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _expanded = false;
            _drag = null;
            InvalidateVisual();
        }
    }
    public bool HasHandMotion => ActiveHandReplay is not null && _motion is not null;
    internal string? RenderFailure => _scene.Failure;
    internal bool WaitingForPlan { get; set; }
    internal ButtonMotion? Buttons { get; set; }
    internal CameraSettings Camera { get; set; } = new();
    internal event Action? CameraChanged;
    private PlayerMotion? _motion;
    private readonly ReplayScene _scene = new();
    private readonly List<ChartNote> _visible = [];
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(1d / 24) };
    private readonly System.Diagnostics.Stopwatch _idleClock = new();
    private bool AnimateIdle => Layout != ViewLayout.Flat && (WaitingForPlan || Session == null) && RenderFailure == null;

    public GameView()
    {
        _idle.Tick += (_, _) =>
        {
            if (!AnimateIdle || !IsEffectivelyVisible)
            {
                _idle.Stop();
                return;
            }
            if (TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized }) return;
            _scene.IdleTime = _idleClock.Elapsed.TotalSeconds;
            InvalidateVisual();
        };
    }

    private enum Gesture { Rotate, Pan, Move, Resize }
    private (Gesture Mode, Point Last)? _drag;
    private bool _expanded;
    private bool HasOrbit => Layout is ViewLayout.ThirdPerson or ViewLayout.Dual;
    private bool ShowInset => Layout == ViewLayout.Dual && !_expanded;
    private Rect OrbitBounds => ShowInset ? Camera.Inset(Bounds.Size) : new Rect(Bounds.Size);
    private static readonly IBrush BackgroundBrush = Brush.Parse("#101216");
    private static readonly IBrush MutedBrush = Brush.Parse("#7490B4");
    private static readonly IBrush ArenaBrush = Brush.Parse("#101F37");
    private static readonly Pen InnerRingPen = new(Brush.Parse("#233650"), .015);
    private static readonly Pen TickPen = new(Brush.Parse("#7088AA"), .035);
    private static readonly Pen RingPen = new(Brush.Parse("#314663"), .025);
    private HandReplay? ActiveHandReplay => Session?.Mode == PlayMode.Algorithm ? HandReplay : null;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pointer = e.GetCurrentPoint(this);
        var point = pointer.Position;
        var rect = OrbitBounds;
        if (!HasOrbit || !rect.Contains(point))
        {
            if (Layout == ViewLayout.Flat || e.ClickCount != 2 || !pointer.Properties.IsLeftButtonPressed) return;
            Camera.EyeDistance = CameraSettings.DefaultEyeDistance;
            CameraChanged?.Invoke();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && pointer.Properties.IsLeftButtonPressed)
        {
            if (Layout == ViewLayout.Dual) _expanded = !_expanded;
            else Camera.Reset();
            CameraChanged?.Invoke();
            InvalidateVisual();
        }
        else
        {
            if (!pointer.Properties.IsLeftButtonPressed && !pointer.Properties.IsRightButtonPressed) return;
            var mode = pointer.Properties.IsRightButtonPressed ? Gesture.Pan :
                ShowInset && point.Y < rect.Y + 23 ? Gesture.Move :
                ShowInset && point.X > rect.Right - 24 && point.Y > rect.Bottom - 24 ? Gesture.Resize : Gesture.Rotate;
            _drag = (mode, point);
            e.Pointer.Capture(this);
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } drag) return;
        var point = e.GetPosition(this);
        var delta = point - drag.Last;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) delta *= .25;
        var rect = OrbitBounds;
        switch (drag.Mode)
        {
            case Gesture.Rotate:
                Camera.Yaw = MathF.IEEERemainder(Camera.Yaw - (float)delta.X * .008f, MathF.Tau);
                Camera.Pitch = Math.Clamp(Camera.Pitch + (float)delta.Y * .007f, -.55f, 1.54f);
                break;
            case Gesture.Pan:
                Camera.Pan(delta, rect.Size, ShowInset && Camera.InsetPortrait);
                break;
            case Gesture.Move:
                Camera.MoveInset(Bounds.Size, rect, delta);
                break;
            case Gesture.Resize:
                Camera.ResizeInset(Bounds.Size, rect, delta);
                break;
        }
        _drag = (drag.Mode, point);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag != null) e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (_drag != null) CameraChanged?.Invoke();
        _drag = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Layout == ViewLayout.Flat) return;
        float steps = (float)e.Delta.Y * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .25f : 1);
        if (HasOrbit && OrbitBounds.Contains(e.GetPosition(this)))
            Camera.Distance = Math.Clamp(Camera.Distance * MathF.Pow(.89f, steps), .45f, 52);
        else
            Camera.EyeDistance = Math.Clamp(Camera.EyeDistance * MathF.Pow(.95f, steps), 1.8f, 3.4f);
        CameraChanged?.Invoke();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _idle.Stop();
        _idleClock.Reset();
        _scene.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));
        var unit = Math.Min(Bounds.Width, Bounds.Height) / 11.8;
        if (unit <= 0) return;
        using var clip = context.PushClip(new Rect(Bounds.Size));
        if (Layout != ViewLayout.Flat)
        {
            var layout = _expanded ? ViewLayout.ThirdPerson : Layout;
            _scene.Draw(context, Bounds.Size, layout, Camera, HasHandMotion ? _motion : null,
                Session, WaitingForPlan, Buttons, Time, DrawChart, Ending);
            if (AnimateIdle && !_idle.IsEnabled && TopLevel.GetTopLevel(this) != null)
            {
                _idleClock.Restart();
                _idle.Start();
            }
            if (!AnimateIdle) _scene.IdleTime = 0;
            if (ShowInset && RenderFailure == null)
            {
                var rect = OrbitBounds;
                context.DrawRectangle(null, new Pen(Brushes.SlateGray, 1), rect);
                context.DrawLine(new Pen(Brushes.LightGray, 3), new(rect.Center.X - 14, rect.Top + 9), new(rect.Center.X + 14, rect.Top + 9));
                context.DrawLine(new Pen(Brushes.LightGray, 2), new(rect.Right - 5, rect.Bottom - 14), new(rect.Right - 14, rect.Bottom - 5));
            }
        }
        if (Layout == ViewLayout.Flat || RenderFailure != null)
        {
            using (context.PushTransform(Matrix.CreateScale(unit, unit) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
                DrawChart(context);
            if (Layout != ViewLayout.Flat && RenderFailure is { } failure)
            {
                var message = new FormattedText(failure, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default), 13, Brushes.LightSalmon) { MaxTextWidth = Math.Max(1, Bounds.Width - 24) };
                context.FillRectangle(BackgroundBrush, new Rect(0, 0, Bounds.Width, message.Height + 24));
                context.DrawText(message, new Point(12, 12));
            }
        }
    }

    private void DrawChart(DrawingContext context)
    {
        DrawArena(context);
        if (Ending >= 0)
        {
            if (Ending < AllPerfect.TitleDuration)
            {
                AllPerfect.Draw(context, Ending);
            }
            else Text(context, Session?.Achievement.DisplayText ?? "—", default, .65, Brushes.White);
            return;
        }
        if (ShowSensors || HighlightContacts) DrawSensors(context);
        if (ShowHandTrails) DrawHandTrails(context);
        if (Chart is null) return;

        // Tracks and guide rings sit behind note bodies; judgements sit above them.
        Text(context, "达成率", new Point(0, -.32), .20, MutedBrush);
        Text(context, Session?.Achievement.DisplayText ?? "—", new Point(0, .13), .48, Brushes.White);
        _visible.Clear();
        foreach (var note in Chart.Notes)
            if (Visible(note)) _visible.Add(note);
        foreach (var note in _visible)
            if (note.Kind == NoteKind.Slide) DrawSlide(context, note);
        DrawEachLines(context);
        if (ShowHandMarkers) DrawHandMarkers(context);
        foreach (var note in _visible)
            if (note.Kind is NoteKind.Tap or NoteKind.Hold) DrawGuide(context, note);
        for (int i = _visible.Count - 1; i >= 0; i--)
        {
            var note = _visible[i];
            switch (note.Kind)
            {
                case NoteKind.Tap: DrawTap(context, note); break;
                case NoteKind.Hold: DrawHold(context, note); break;
                case NoteKind.Touch: case NoteKind.TouchHold: DrawTouch(context, note); break;
            }
        }
        DrawTouchBorders(context);
        DrawJudgements(context);
    }

    private void DrawArena(DrawingContext context)
    {
        context.DrawEllipse(ArenaBrush, null, default, NoteMotion.RingRadius, NoteMotion.RingRadius);
        context.DrawEllipse(null, RingPen, default, NoteMotion.RingRadius, NoteMotion.RingRadius);
        context.DrawEllipse(null, InnerRingPen, default, NoteMotion.InnerRadius, NoteMotion.InnerRadius);
        for (var i = 1; i <= 8; i++)
        {
            if (Layout == ViewLayout.Flat || RenderFailure != null)
                Text(context, i.ToString(), RingPosition(i, 5.34), .2, MutedBrush);
            var a = RingPosition(i, 4.67); var b = RingPosition(i, 4.91);
            context.DrawLine(TickPen, a, b);
        }
        Sprite(context, "outline.png", default);
    }

    public static Point RingPosition(int button, double radius = NoteMotion.RingRadius)
    {
        var angle = Angle(button);
        return new Point(Math.Sin(angle) * radius, -Math.Cos(angle) * radius);
    }
    private static double Angle(int button) => Math.PI / 8 + (button - 1) * Math.PI / 4;
    private static Point World(ChartPoint p) => new(p.X * NoteMotion.RingRadius, p.Y * NoteMotion.RingRadius);
    private static FormattedText Label(string value, double size, IBrush brush) =>
        new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Microsoft YaHei UI, PingFang SC, Heiti SC"), size, brush);
    private static void Text(DrawingContext context, string value, Point center, double size, IBrush brush) =>
        Text(context, Label(value, size, brush), center);
    private static void Text(DrawingContext context, FormattedText text, Point center) =>
        context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    private static StreamGeometry Polygon(params Point[] points)
    {
        var geometry = new StreamGeometry();
        using var drawing = geometry.Open();
        drawing.BeginFigure(points[0], true);
        foreach (var p in points.Skip(1)) drawing.LineTo(p);
        drawing.EndFigure(true);
        return geometry;
    }
}
