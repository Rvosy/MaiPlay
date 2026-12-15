using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;
using MaiPlay.Skins;

namespace MaiPlay.Rendering;

public sealed partial class GameView
{
    private const double SlideJudgementLifetime = .5;

    // 按起拍排序的谱面中，长按和 Slide 可跨过许多短音。前缀最大截止时间允许
    // 在拖动进度条后直接二分定位，仍保留未结束的长音和尾判。乱序输入沿用全量绘制。
    private static double[] BuildDeadlines(Chart? chart)
    {
        if (chart == null) return [];
        var notes = chart.Notes;
        var deadlines = new double[notes.Count];
        var latest = double.NegativeInfinity;
        for (var i = 0; i < notes.Count; i++)
        {
            if (i > 0 && notes[i].Time < notes[i - 1].Time) return [];
            latest = Math.Max(latest, PlaybackSession.MissDeadline(notes[i]));
            deadlines[i] = latest;
        }
        return deadlines;
    }

    internal (int First, int End) NoteRange()
    {
        if (Chart == null) return (0, 0);
        var notes = Chart.Notes;
        if (_deadlines.Length == 0) return (0, notes.Count);
        var cutoff = Math.Min(Time, Session?.Time ?? Time) - SlideJudgementLifetime
            - NoteMotion.SlideClearTime - 2 * PlaybackSession.LogicStep;
        var first = Array.BinarySearch(_deadlines, cutoff);
        if (first < 0) first = ~first;
        else while (first > 0 && _deadlines[first - 1] == cutoff) first--;
        var lead = Math.Max(NoteMotion.TapLeadIn(TapSpeed),
            Math.Max(NoteMotion.TouchLeadIn(TouchSpeed), NoteMotion.SlideLeadIn(TapSpeed)));
        var until = Time + Math.Max(lead, HeadJudgements.EarlyInputWindow) + PlaybackSession.LogicStep;
        var end = first;
        while (end < notes.Count && notes[end].Time <= until) end++;
        return (first, end);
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
        if (Session?.GetResult(n) is { } result)
            return n.Kind == NoteKind.Slide && NoteMotion.SlideExitAlpha(Time, result) > 0;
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
        var p = RingPosition(note.StartPosition, pose.Radius * NoteMotion.RingRadius);
        var scale = pose.Scale;
        var age = Math.Max(0, Time - (note.Time - NoteMotion.TapLeadIn(TapSpeed)));
        var angle = Angle(note.StartPosition) - note.StarRotateSpeed * Math.PI / 180 * age;
        Sprite(context, SkinSprites.Tap(note), p, angle, scale);
        if (note.IsEx) Sprite(context, SkinSprites.Ex(note), p, angle, scale, tint: ExTint(note));
    }

    private void DrawHold(DrawingContext context, ChartNote note)
    {
        var pose = NoteMotion.Hold(Time, note.Time, note.Duration, TapSpeed);
        var head = pose.HeadRadius * NoteMotion.RingRadius;
        var tail = pose.TailRadius * NoteMotion.RingRadius;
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
        var result = Session?.GetResult(note);
        var exit = NoteMotion.SlideExitAlpha(Time, result);
        var progress = NoteMotion.SlideStarProgress(note, Time, result);
        var consumed = Session?.GetSlideDisplayProgress(note) ?? 0;
        // 超时仍有未触发的区，原地淡出。成功时让箭头顺序退到末端。
        var alpha = NoteMotion.SlideAlpha(Time, note.Time, TapSpeed, path.IsWifi);
        using (context.PushOpacity(result is { DifferenceSeconds: null } ? alpha * exit : alpha))
        {
            if (path.IsWifi) DrawWifi(context, note, consumed);
            else
            {
                var sprite = $"SlideSkins/slide{SkinSprites.Variant(note)}.png";
                foreach (var arrow in path.VisibleArrows(consumed))
                {
                    using var opacity = arrow.Alpha < 1 ? context.PushOpacity(arrow.Alpha) : default;
                    Sprite(context, sprite, World(arrow.Position), arrow.Angle);
                }
            }
        }
        var starPose = NoteMotion.SlideStar(Time, note.Time, note.SlideStartTime);
        if (!starPose.Visible) return;
        using var starOpacity = context.PushOpacity(starPose.Alpha * exit);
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

    private void DrawJudgements(DrawingContext context, int first, int end)
    {
        if (Chart is null || Session is null) return;
        for (var index = first; index < end; index++)
        {
            var n = Chart.Notes[index];
            var result = Session.GetResult(n);
            if (result is null) continue;
            var miss = result.Kind == PlaybackEventKind.Miss;
            var elapsed = Time - result.Time;
            if (n.Kind == NoteKind.Slide) elapsed -= NoteMotion.SlideClearTime;
            var lifetime = n.Kind == NoteKind.Slide ? SlideJudgementLifetime : .35;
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

    private static uint ExTint(ChartNote n) => n.IsEach || n.IsBreak ? 0xFFFFFF77u : n.IsStar ? 0xFFFFFFFFu : 0xFFFFACE1u;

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
