using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

public sealed partial class GameView
{
    private (SensorArea Area, StreamGeometry Shape)[]? _regions;
    private (SensorArea Area, Point Center, FormattedText Off, FormattedText On)[]? _labels;
    private StreamGeometry[]? _buttonRegions;
    private static readonly SensorArea[] SensorAreas = Enum.GetValues<SensorArea>();
    private static readonly IBrush SensorFill = Brush.Parse("#164F6884");
    private static readonly Pen SensorEdge = new(Brush.Parse("#7290AE"), .018);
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

    private void DrawSensors(DrawingContext context)
    {
        _regions ??= ContactMapper.SensorPolygons.Select(p => (p.Area, Polygon(p.Points.Select(World).ToArray()))).ToArray();
        foreach (var (area, geometry) in _regions)
        {
            if (ShowSensors) context.DrawGeometry(SensorFill, SensorEdge, geometry);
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
        _buttonRegions ??= ContactMapper.ButtonPolygons.Select(p => Polygon(p.Select(World).ToArray())).ToArray();
        for (var i = 0; i < _buttonRegions.Length; i++)
        {
            var active = HighlightContacts && Session?.Inputs.IsButtonOn(i + 1) == true;
            if (!ShowSensors && !active) continue;
            var geometry = _buttonRegions[i];
            if (ShowSensors) context.DrawGeometry(SensorFill, SensorEdge, geometry);
            if (active) DrawContactRegion(context, geometry, Session!.Inputs.ButtonSources(i + 1));
        }
    }

    private void DrawContactRegion(DrawingContext context, Geometry geometry, IReadOnlySet<string> sources, SensorArea? area = null)
    {
        var left = false; var right = false;
        if (ActiveHandReplay is { } replay)
            foreach (var source in sources)
            {
                var hand = replay.HandForSource(source);
                left |= hand == HandSide.Left;
                right |= hand == HandSide.Right;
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
            var pressed = HasActiveContact(Session!.Inputs, replay, hand);
            // 标记随谱面缩放，仅表示手位，不代表接触面积。
            var fill = pressed ? hand == HandSide.Left ? LeftPressedBrush : RightPressedBrush : brush;
            context.DrawEllipse(fill, pressed ? HandPressedPen : HandIdlePen, p, HandMarkerRadius, HandMarkerRadius);
        }
    }

    private static bool HasActiveContact(InputState inputs, HandReplay replay, HandSide hand)
    {
        for (var button = 1; button <= 8; button++)
            if (inputs.IsButtonOn(button))
                foreach (var source in inputs.ButtonSources(button))
                    if (replay.HandForSource(source) == hand) return true;
        foreach (var area in SensorAreas)
            if (inputs.IsSensorOn(area))
                foreach (var source in inputs.SensorSources(area))
                    if (replay.HandForSource(source) == hand) return true;
        return false;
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
}
