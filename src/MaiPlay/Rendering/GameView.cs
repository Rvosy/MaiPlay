using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Skins;

namespace MaiPlay.Rendering;

/// <summary>Draws the current audio-clock instant; never advances chart time itself.</summary>
public sealed class GameView : Control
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
    private (SensorArea Area, StreamGeometry Shape)[]? _regions;
    private (SensorArea Area, Point Center, FormattedText Off, FormattedText On)[]? _labels;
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
    private static readonly Pen RingPen = new(Brush.Parse("#314663"), .025);
    private const double HandMarkerRadius = .42;
    private static readonly IBrush LeftHandBrush = Brush.Parse("#318CE7");
    private static readonly IBrush RightHandBrush = Brush.Parse("#E74C5B");
    private static readonly IBrush LeftPressedBrush = Brush.Parse("#91D5FF");
    private static readonly IBrush RightPressedBrush = Brush.Parse("#FF9CA7");
    private static readonly Pen HandIdlePen = new(Brush.Parse("#17263E"), .055);
    private static readonly Pen HandPressedPen = new(Brushes.White, .065);
    private static readonly IBrush LeftContactBrush = Brush.Parse("#66138DFF");
    private static readonly IBrush RightContactBrush = Brush.Parse("#66FF304B");
    private static readonly Pen LeftContactEdge = new(Brush.Parse("#C266CCFF"), .042);
    private static readonly Pen RightContactEdge = new(Brush.Parse("#C2FF8694"), .042);
    private static readonly IBrush UnknownContactBrush = Brush.Parse("#3851E6AC");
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
                Camera.Pan(delta, rect.Height);
                break;
            case Gesture.Move:
                Camera.InsetX = Math.Clamp(Camera.InsetX + delta.X / Math.Max(1, Bounds.Width - rect.Width - 20), 0, 1);
                Camera.InsetY = Math.Clamp(Camera.InsetY + delta.Y / Math.Max(1, Bounds.Height - rect.Height - 20), 0, 1);
                break;
            case Gesture.Resize:
                Camera.InsetWidth = Math.Clamp((rect.Width + delta.X) / Bounds.Width, .20, .56);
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
        context.DrawEllipse(Brush.Parse("#101F37"), null, default, 4.8, 4.8);
        context.DrawEllipse(null, RingPen, default, 4.8, 4.8);
        context.DrawEllipse(null, new Pen(Brush.Parse("#233650"), .015), default, 1.225, 1.225);
        for (var i = 1; i <= 8; i++)
        {
            if (Layout == ViewLayout.Flat || RenderFailure != null)
                Text(context, i.ToString(), RingPosition(i, 5.34), .2, MutedBrush);
            var a = RingPosition(i, 4.67); var b = RingPosition(i, 4.91);
            context.DrawLine(new Pen(Brush.Parse("#7088AA"), .035), a, b);
        }
        Sprite(context, "outline.png", default);
    }

    private void DrawSensors(DrawingContext context)
    {
        var off = Brush.Parse("#164F6884");
        var edge = new Pen(Brush.Parse("#526C86"), .018);
        _regions ??= ContactMapper.SensorPolygons.Select(p => (p.Area, Polygon(p.Points.Select(World).ToArray()))).ToArray();
        foreach (var (area, geometry) in _regions)
        {
            if (ShowSensors) context.DrawGeometry(off, edge, geometry);
            if (HighlightContacts && Session?.Inputs.IsSensorOn(area) == true)
                DrawContactRegion(context, geometry, Session.Inputs.SensorSources(area), area);
        }
        if (ShowSensors)
        {
            _labels ??= ContactMapper.SensorPolygons.GroupBy(p => p.Area).Select(group =>
            {
                var points = group.SelectMany(p => p.Points).ToArray();
                var center = group.Key == SensorArea.C ? new Point(0, -.8)
                    : World(new ChartPoint(points.Average(p => p.X), points.Average(p => p.Y)));
                var name = group.Key.ToString();
                return (group.Key, center, Label(name, .17, MutedBrush), Label(name, .17, Brushes.White));
            }).ToArray();
            foreach (var label in _labels)
            {
                var active = HighlightContacts && Session?.Inputs.IsSensorOn(label.Area) == true;
                Text(context, active ? label.On : label.Off, label.Center);
            }
        }
        if (Layout != ViewLayout.Flat && RenderFailure == null) return;
        for (var i = 0; i < ContactMapper.ButtonPolygons.Count; i++)
        {
            var active = HighlightContacts && Session?.Inputs.IsButtonOn(i + 1) == true;
            if (!ShowSensors && !active) continue;
            var geometry = Polygon(ContactMapper.ButtonPolygons[i].Select(World).ToArray());
            if (ShowSensors) context.DrawGeometry(off, edge, geometry);
            if (active) DrawContactRegion(context, geometry, Session!.Inputs.ButtonSources(i + 1));
        }
    }

    private void DrawContactRegion(DrawingContext context, Geometry geometry, IReadOnlySet<string> sources, SensorArea? area = null)
    {
        var left = false; var right = false;
        if (ActiveHandReplay is { } replay)
            foreach (var source in sources)
            {
                left |= replay.HandForSource(source) == HandSide.Left;
                right |= replay.HandForSource(source) == HandSide.Right;
            }
        if (left && right)
        {
            // C 由两个半区组成，整块只沿屏幕中线分色一次。描边与填色一起裁切。
            var bounds = geometry.GetRenderBounds(LeftContactEdge);
            var split = area == SensorArea.C ? 0 : geometry.Bounds.Center.X;
            using (context.PushClip(new Rect(bounds.X, bounds.Y, split - bounds.X, bounds.Height)))
                context.DrawGeometry(LeftContactBrush, LeftContactEdge, geometry);
            using (context.PushClip(new Rect(split, bounds.Y, bounds.Right - split, bounds.Height)))
                context.DrawGeometry(RightContactBrush, RightContactEdge, geometry);
        }
        else if (left) context.DrawGeometry(LeftContactBrush, LeftContactEdge, geometry);
        else if (right) context.DrawGeometry(RightContactBrush, RightContactEdge, geometry);
        else context.DrawGeometry(UnknownContactBrush, null, geometry);
    }

    private void DrawHandMarkers(DrawingContext context)
    {
        if (ActiveHandReplay is not { } replay) return;
        foreach (var hand in replay.Hands)
        {
            if (replay.PoseAt(hand, Time) is not { } pose) continue;
            var p = World(pose.Position);
            var brush = hand == HandSide.Left ? LeftHandBrush : RightHandBrush;
            var pressed = Session is { } session &&
                (Enumerable.Range(1, 8).Any(i => session.Inputs.ButtonSources(i).Any(s => replay.HandForSource(s) == hand)) ||
                 Enum.GetValues<SensorArea>().Any(a => session.Inputs.SensorSources(a).Any(s => replay.HandForSource(s) == hand)));
            // 标记随谱面缩放，仅表示手位，不代表接触面积。
            var fill = pressed ? hand == HandSide.Left ? LeftPressedBrush : RightPressedBrush : brush;
            context.DrawEllipse(fill, pressed ? HandPressedPen : HandIdlePen, p, HandMarkerRadius, HandMarkerRadius);
        }
    }

    private void DrawHandTrails(DrawingContext context)
    {
        if (ActiveHandReplay is not { } replay) return;
        const double duration = .30;
        const int steps = 36;
        foreach (var hand in replay.Hands)
        {
            var color = ((ISolidColorBrush)(hand == HandSide.Left ? LeftHandBrush : RightHandBrush)).Color;
            var points = new Point?[steps + 1];
            var offsets = new Vector[steps + 1];
            for (var i = 0; i <= steps; i++)
                if (replay.PoseAt(hand, Time - duration + duration * i / steps) is { } pose)
                    points[i] = World(pose.Position);
            for (var i = 0; i <= steps; i++)
            {
                if (points[i] is not { } point) continue;
                var previous = i - 1;
                var next = i + 1;
                while (previous >= 0 && points[previous] == point) previous--;
                while (next <= steps && points[next] == point) next++;
                Vector incoming = previous >= 0 && points[previous] is { } a ? point - a : default;
                Vector outgoing = next <= steps && points[next] is { } b ? b - point : default;
                if (incoming.Length > 0) incoming /= incoming.Length;
                if (outgoing.Length > 0) outgoing /= outgoing.Length;
                var direction = incoming + outgoing;
                if (direction.Length < .001) direction = outgoing.Length > 0 ? outgoing : incoming;
                if (direction.Length == 0) continue;
                var radius = HandMarkerRadius * .85 * Math.Sqrt(i / (double)steps);
                offsets[i] = new Vector(-direction.Y, direction.X) * (radius / direction.Length);
            }
            for (var i = 0; i < steps; i++)
            {
                if (points[i] is not { } before || points[i + 1] is not { } after || before == after) continue;
                // 相邻片段共用边界，避免半透明圆头重叠形成圆珠纹理。
                var geometry = Polygon(before + offsets[i], after + offsets[i + 1],
                    after - offsets[i + 1], before - offsets[i]);
                var bounds = geometry.Bounds;
                var brush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint((before.X - bounds.X) / bounds.Width, (before.Y - bounds.Y) / bounds.Height, RelativeUnit.Relative),
                    EndPoint = new RelativePoint((after.X - bounds.X) / bounds.Width, (after.Y - bounds.Y) / bounds.Height, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Avalonia.Media.Color.FromArgb((byte)(140 * Math.Pow(i / (double)steps, 2)), color.R, color.G, color.B), 0),
                        new(Avalonia.Media.Color.FromArgb((byte)(140 * Math.Pow((i + 1d) / steps, 2)), color.R, color.G, color.B), 1)
                    }
                };
                context.DrawGeometry(brush, null, geometry);
            }
        }
    }

    private bool Visible(ChartNote n)
    {
        var appeared = n.Kind switch
        {
            NoteKind.Touch or NoteKind.TouchHold => NoteMotion.Touch(Time, n.Time, TouchSpeed).Visible,
            NoteKind.Slide => Time >= n.Time - NoteMotion.SlideLeadIn(TapSpeed),
            _ => NoteMotion.Tap(Time, n.Time, TapSpeed).Visible
        };
        if (!appeared) return false;
        if (Session?.GetResult(n) is not null) return false;
        return Session is not null || Time <= n.EndTime;
    }

    private void DrawGuide(DrawingContext context, ChartNote note)
    {
        if (note.Kind == NoteKind.Hold)
        {
            var pose = NoteMotion.Hold(Time, note.Time, note.Duration, TapSpeed);
            if (pose.GuideVisible) Sprite(context, SkinSprites.Guide(note), default, Angle(note.StartPosition), pose.GuideRadius);
        }
        else
        {
            var pose = NoteMotion.Tap(Time, note.Time, TapSpeed);
            if (pose.GuideVisible) Sprite(context, SkinSprites.Guide(note), default, Angle(note.StartPosition), pose.GuideRadius);
        }
    }

    private void DrawEachLines(DrawingContext context)
    {
        if (Skin is null || Chart is null) return;
        foreach (var group in _visible.Where(n => n.IsEach && n.Kind is NoteKind.Tap or NoteKind.Hold).GroupBy(n => n.Time))
        {
            var pose = NoteMotion.Tap(Time, group.Key, TapSpeed);
            if (!pose.GuideVisible) continue;
            var notes = group.OrderBy(n => n.StartPosition).ToArray();
            for (var i = 0; i < notes.Length - 1; i++)
            {
                var a = notes[i].StartPosition; var b = notes[i + 1].StartPosition;
                var distance = b - a;
                if (distance > 4) { (a, b) = (b, a); distance = 8 - distance; }
                if (distance == 0) continue;
                Sprite(context, $"NoteGuideSkins/EachLine{distance}.png", default, (a - 1) * Math.PI / 4,
                    pose.GuideRadius);
            }
        }
    }

    private void DrawTap(DrawingContext context, ChartNote note)
    {
        var pose = NoteMotion.Tap(Time, note.Time, TapSpeed);
        var p = RingPosition(note.StartPosition, pose.Radius * 4.8);
        var scale = pose.Scale;
        var age = Math.Max(0, Time - (note.Time - NoteMotion.TapLeadIn(TapSpeed)));
        var angle = Angle(note.StartPosition) - note.StarRotateSpeed * Math.PI / 180 * age;
        Sprite(context, SkinSprites.Tap(note), p, angle, scale);
        if (note.IsEx) Sprite(context, SkinSprites.Ex(note), p, angle, scale, tint: ExTint(note));
    }

    private void DrawHold(DrawingContext context, ChartNote note)
    {
        var pose = NoteMotion.Hold(Time, note.Time, note.Duration, TapSpeed);
        var head = pose.HeadRadius * 4.8;
        var tail = pose.TailRadius * 4.8;
        var length = head - tail + (pose.Scale < 1 ? 1.42 : 1.4);
        var midpoint = RingPosition(note.StartPosition, (head + tail) / 2);
        var scale = pose.Scale;
        var active = Time >= note.Time;
        var holding = Session?.IsHolding(note) == true;
        var released = active && !holding;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateRotation(Angle(note.StartPosition))
                                                   * Matrix.CreateTranslation(midpoint.X, midpoint.Y));
        NineSlice(context, SkinSprites.Hold(note, holding, released), 1.22, length);
        if (note.IsEx) NineSlice(context, SkinSprites.Ex(note), 1.22, length, ExTint(note));
        if (pose.EndPointVisible) Sprite(context, SkinSprites.HoldEnd(note), new Point(0, length / 2 - .6825));
    }

    private void DrawTouch(DrawingContext context, ChartNote note)
    {
        var p = TouchPosition(note.TouchArea, note.StartPosition);
        var hold = note.Kind == NoteKind.TouchHold;
        var pose = NoteMotion.Touch(Time, note.Time, TouchSpeed);
        var fanDistance = .226 + pose.FanOffset;
        // TouchHold border has lower sorting order than the four fans.
        if (hold && pose.Arrived)
        {
            var released = Session?.IsHolding(note) != true;
            var border = released ? "TouchHoldSkins/touchhold_off.png"
                : $"TouchHoldSkins/touchhold{(note.IsBreak ? "_break" : "")}_border.png";
            var progress = Math.Clamp((Time - note.Time) / Math.Max(note.Duration, .001), 0, 1);
            if (progress > 0) using (context.PushGeometryClip(Sector(p, 1.2, progress))) Sprite(context, border, p);
        }
        using (context.PushOpacity(pose.FanAlpha))
        for (var i = 3; i >= 0; i--)
        {
            var a = i * Math.PI / 2 + (hold ? Math.PI / 4 : 0);
            var fan = new Point(p.X + Math.Sin(a) * fanDistance, p.Y - Math.Cos(a) * fanDistance);
            Sprite(context, hold ? $"TouchHoldSkins/touchhold{(note.IsBreak ? "_break" : "")}_{i}.png"
                : $"TouchSkins/touch{SkinSprites.Variant(note)}.png", fan, Math.PI + a);
        }
        Sprite(context, SkinSprites.TouchPoint(note), p);
        if (!hold && pose.Arrived) Sprite(context, "TouchSkins/touch_just.png", p);
    }

    private void DrawTouchBorders(DrawingContext context)
    {
        if (Chart is null || Skin is null) return;
        foreach (var group in _visible.Where(n => n.Kind is NoteKind.Touch or NoteKind.TouchHold)
                     .GroupBy(n => n.TouchArea))
        {
            var queued = group.OrderBy(n => n.Time).Take(3).ToArray();
            // Upstream TouchBorder uses the second and third queued note's colour.
            for (var i = 1; i < queued.Length; i++)
                Sprite(context, SkinSprites.TouchBorder(queued[i], i + 1), TouchPosition(queued[i].TouchArea, queued[i].StartPosition));
        }
    }

    private void DrawSlide(DrawingContext context, ChartNote note)
    {
        var path = note.SlidePath;
        if (path is null) return;
        var progress = Math.Clamp((Time - note.SlideStartTime) / note.Duration, 0, 1);
        double Consumed(int branch) => Session?.GetSlideProgress(note, branch) ?? 0;
        using (context.PushOpacity(NoteMotion.SlideAlpha(Time, note.Time, TapSpeed, path.IsWifi)))
        {
        if (path.IsWifi)
        {
            DrawWifi(context, note, Enumerable.Range(0, path.Branches.Count).Min(Consumed));
        }
        else
        {
            foreach (var branch in Enumerable.Range(0, path.Branches.Count))
            {
                var points = path.Branches[branch];
                var distance = 0d;
                for (var i = 1; i < points.Count; i++) distance += points[i].DistanceTo(points[i - 1]);
                var count = Math.Max(2, (int)(distance * 4.8 / .48));
                for (var i = 0; i <= count; i++)
                {
                    var t = (i + .5) / (count + 1);
                    if (t < Consumed(branch)) continue;
                    var p = World(path.PointAtDistance(t, branch));
                    var before = path.PointAtDistance(Math.Max(0, t - .0001), branch);
                    var after = path.PointAtDistance(Math.Min(1, t + .0001), branch);
                    var a = Math.Atan2(after.Y - before.Y, after.X - before.X) + Math.PI;
                    Sprite(context, $"SlideSkins/slide{SkinSprites.Variant(note)}.png", p, a);
                }
            }
        }
        }
        var starPose = NoteMotion.SlideStar(Time, note.Time, note.SlideStartTime);
        if (!starPose.Visible) return;
        using var starOpacity = context.PushOpacity(starPose.Alpha);
        for (var branch = 0; branch < path.Branches.Count; branch++)
        {
            var p = World(path.PointAt(progress, branch));
            var tangent = path.TangentAt(progress, branch);
            var angle = path.IsWifi ? Math.PI + (branch == 0 ? 1 : branch == 1 ? 0 : 2) * Math.PI / 8 + (note.StartPosition - 1) * Math.PI / 4
                : Math.Atan2(tangent.Y, tangent.X) + Math.PI * .9;
            Sprite(context, $"StarSkins/star{SkinSprites.Variant(note)}.png", p, angle, starPose.Scale);
        }
    }

    // Native prefab positions are for 1w5. The source sprites intentionally have
    // different widths; a single stretched fan image is not equivalent.
    private static readonly Point[] WifiPositions =
    [new(1.578,-3.894), new(1.389,-3.392), new(1.1561913,-2.811), new(.911,-2.204), new(.641,-1.597),
     new(.329,-.841), new(.017,-.113), new(-.28,.61), new(-.577,1.321), new(-.864,2.05), new(-1.225,2.868)];

    private void DrawWifi(DrawingContext context, ChartNote note, double consumed)
    {
        using var tr = context.PushTransform(Matrix.CreateRotation((note.StartPosition - 1) * Math.PI / 4));
        for (var i = 0; i < 11; i++)
            if ((i + 1d) / 12 >= consumed)
                Sprite(context, $"WifiSkins/wifi{SkinSprites.Variant(note)}_{i}.png", WifiPositions[i], mirrorX: true);
    }

    private void DrawJudgements(DrawingContext context)
    {
        if (Chart is null) return;
        foreach (var n in Chart.Notes)
        {
            var result = Session?.GetResult(n);
            if (result is null) continue;
            var miss = result.Kind == PlaybackEventKind.Miss;
            var elapsed = Time - result.Time;
            var lifetime = n.Kind == NoteKind.Slide ? .5 : .35;
            if (elapsed < 0 || elapsed > lifetime) continue;
            var p = n.Kind is NoteKind.Touch or NoteKind.TouchHold ? TouchPosition(n.TouchArea, n.StartPosition)
                : RingPosition(n.Kind == NoteKind.Slide ? n.EndPosition : n.StartPosition);
            using var opacity = context.PushOpacity(Math.Clamp(1 - elapsed / lifetime, 0, 1));
            if (!miss)
            {
                context.DrawEllipse(null, new Pen(Color(n), .05), p, .3 + elapsed * 2.4, .3 + elapsed * 2.4);
                if (n.IsFirework)
                    for (var i = 0; i < 12; i++)
                    {
                        var a = i * Math.PI / 6;
                        var r = .45 + elapsed * 3;
                        context.DrawLine(new Pen(Color(n), .045), new Point(p.X + Math.Sin(a) * r, p.Y + Math.Cos(a) * r),
                            new Point(p.X + Math.Sin(a) * (r + .2), p.Y + Math.Cos(a) * (r + .2)));
                    }
            }
            var timing = JudgementDisplay.Timing(result);
            if (n.Kind == NoteKind.Slide)
            {
                var layout = SlideJudgementLayout.Get(n.SlidePath!);
                Sprite(context, JudgementDisplay.SlideSprite(layout.Shape, result.Grade), layout.Position, layout.Angle);
            }
            else
            {
                var touch = n.Kind is NoteKind.Touch or NoteKind.TouchHold;
                var radius = Math.Sqrt(p.X * p.X + p.Y * p.Y);
                var rotation = touch ? radius > 0 ? Math.Atan2(p.X, -p.Y) : 0 : Angle(n.StartPosition);
                var inward = touch ? .66 : 1;
                var textPoint = radius > 0 ? new Point(p.X * (radius - inward) / radius, p.Y * (radius - inward) / radius)
                    : new Point(0, inward);
                if (n.IsBreak && result.Grade == AchievementGrade.Perfect)
                    Sprite(context, "JudgeTextSkins/judge_text_break_2600_shine.png", textPoint, rotation, 1 + elapsed * .35);
                Sprite(context, JudgementDisplay.JudgeSprite(n, result.Grade), textPoint, rotation);
                if (timing.Length > 0)
                    Sprite(context, $"JudgeTextSkins/{timing.ToLowerInvariant()}.png", textPoint + new Vector(Math.Sin(rotation) * -.38, Math.Cos(rotation) * .38), rotation, .8);
            }
        }
    }

    private void Sprite(DrawingContext context, string path, Point position, double angle = 0, double scale = 1, bool mirrorX = false, uint? tint = null)
    {
        var bitmap = tint is uint color ? Skin?.GetTinted(path, color) : Skin?.Get(path);
        if (bitmap is null) return;
        using var tr = context.PushTransform(Matrix.CreateScale(mirrorX ? -scale : scale, scale) * Matrix.CreateRotation(angle)
                                             * Matrix.CreateTranslation(position.X, position.Y));
        var w = bitmap.PixelSize.Width / 100d; var h = bitmap.PixelSize.Height / 100d;
        context.DrawImage(bitmap, new Rect(0, 0, bitmap.Size.Width, bitmap.Size.Height), new Rect(-w / 2, -h / 2, w, h));
    }

    private void NineSlice(DrawingContext context, string path, double width, double height, uint? tint = null)
    {
        var bitmap = tint is uint color ? Skin?.GetTinted(path, color) : Skin?.Get(path);
        if (bitmap is null) return;
        var sourceHeight = bitmap.Size.Height;
        var sourceCap = Math.Min(58d * bitmap.Size.Height / bitmap.PixelSize.Height, sourceHeight / 2);
        var cap = Math.Min(.58, height / 2);
        context.DrawImage(bitmap, new Rect(0, 0, bitmap.Size.Width, sourceCap), new Rect(-width / 2, -height / 2, width, cap));
        if (sourceHeight > sourceCap * 2 && height > cap * 2)
            context.DrawImage(bitmap, new Rect(0, sourceCap, bitmap.Size.Width, sourceHeight - sourceCap * 2),
                new Rect(-width / 2, -height / 2 + cap, width, height - cap * 2));
        context.DrawImage(bitmap, new Rect(0, sourceHeight - sourceCap, bitmap.Size.Width, sourceCap),
            new Rect(-width / 2, height / 2 - cap, width, cap));
    }

    public static Point RingPosition(int button, double radius = 4.8)
    {
        var angle = Angle(button);
        return new Point(Math.Sin(angle) * radius, -Math.Cos(angle) * radius);
    }
    private static double Angle(int button) => Math.PI / 8 + (button - 1) * Math.PI / 4;
    private static uint ExTint(ChartNote n) => n.IsEach || n.IsBreak ? 0xFFFFFF77u : n.IsStar ? 0xFFFFFFFFu : 0xFFFFACE1u;
    private static Point World(ChartPoint p) => new(p.X * 4.8, p.Y * 4.8);
    private static Point TouchPosition(string area, int button)
    {
        var family = area.Length > 0 ? char.ToUpperInvariant(area[0]) : 'C';
        if (family == 'C') return default;
        var radius = family switch { 'A' => 4.0, 'B' => 2.2, 'D' => 4.1, 'E' => 3.1, _ => 0 };
        var a = Angle(button) - (family is 'D' or 'E' ? Math.PI / 8 : 0);
        return new Point(Math.Sin(a) * radius, -Math.Cos(a) * radius);
    }
    private static IBrush Color(ChartNote note) => note.IsBreak ? Brushes.Orange : note.IsEach ? Brushes.Gold
        : note.Kind is NoteKind.Slide or NoteKind.Touch or NoteKind.TouchHold || note.IsStar ? Brushes.Turquoise : Brushes.HotPink;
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
    private static StreamGeometry Sector(Point p, double radius, double progress)
    {
        var points = new List<Point> { p };
        var count = Math.Max(2, (int)(progress * 60));
        for (var i = 0; i <= count; i++)
        {
            var a = progress * Math.Tau * i / count;
            points.Add(new Point(p.X + Math.Sin(a) * radius, p.Y - Math.Cos(a) * radius));
        }
        return Polygon(points.ToArray());
    }
}
