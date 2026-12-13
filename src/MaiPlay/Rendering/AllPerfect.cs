using System.Globalization;
using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal static class AllPerfect
{
    internal const double TitleDuration = 1.05, TurnDuration = .8;
    internal const double LaughStart = TitleDuration + TurnDuration + 1;
    internal const double SoundStart = LaughStart + PlayerModel.Attack;

    internal static double? Schedule(PlaybackSession session, IReadOnlyList<PlaybackEvent> events)
    {
        if (session.Completed != session.Chart.Notes.Count || !events.Any(e => e.IsFinal) || !Achieved(session))
            return null;
        // 早判的星滑也要等轨道走完。歌曲尾奏和谱面结束标记不参与计时。
        return Math.Max(session.LastEvent!.Time, session.Chart.Notes.Max(n => n.EndTime)) + .3;
    }

    internal static bool Achieved(PlaybackSession session) =>
        session.Completed > 0 && session.Completed == session.Chart.Notes.Count &&
        Enum.GetValues<AchievementGrade>().All(grade =>
            session.GradeCounts[(int)grade] == 0 || PlaybackEvent.KindFor(grade) == PlaybackEventKind.Perfect);

    internal static void Draw(DrawingContext dc, double time)
    {
        var scale = .0138 * (.8 + .2 * Math.Min(time / .2, 1));
        using var opacity = dc.PushOpacity(Math.Min(1, (TitleDuration - time) * 6));
        using var transform = dc.PushTransform(Matrix.CreateScale(scale, scale));
        Word(dc, "ALL", -57);
        Word(dc, "PERFECT", 57);
    }

    private static void Word(DrawingContext dc, string text, double y)
    {
        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Arial Black, Segoe UI", FontStyle.Normal, FontWeight.Black), 100, Brushes.White);
        var outline = label.BuildGeometry(default);
        if (outline == null) return;
        var center = outline.Bounds.Center;
        using var transform = dc.PushTransform(Matrix.CreateTranslation(-center.X, y - center.Y));
        dc.DrawGeometry(null, new Pen(Brush.Parse("#492040"), 15, lineJoin: PenLineJoin.Round), outline);
        dc.DrawGeometry(null, new Pen(Brushes.Ivory, 9, lineJoin: PenLineJoin.Round), outline);
        dc.DrawGeometry(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
            GradientStops = new() { new(Colors.Ivory, 0), new(Colors.Gold, .48), new(Colors.DarkOrange, .5), new(Colors.LightYellow, 1) }
        }, new Pen(Brushes.DarkOrange, 3, lineJoin: PenLineJoin.Round), outline);
    }
}
