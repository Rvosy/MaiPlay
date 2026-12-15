using System.Globalization;
using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>机台显示尺寸与曲目副屏贴图。</summary>
internal static class CabinetModel
{
    private static readonly IBrush Shell = Brush.Parse("#F1F5FA"), Red = Brush.Parse("#FC4143"),
        Display = Brush.Parse("#12213C"), Cyan = Brush.Parse("#56D8FF"),
        Yellow = Brush.Parse("#FFE366"), Mint = Brush.Parse("#48E4BC");
    // 传感器坐标与机柜造型使用不同的外键半径。发光键帽中心供落指和绘制共用。
    internal const double ButtonRadius = CabinetGeometry.ButtonFaceRadius;
    internal const float MetersPerUnit = .316f / (float)ButtonRadius;
    // 判定线外留出星头和长条端帽，机台的玻璃网格裁剪圆形边界。手指与画面使用同一投影比例。
    internal const double DisplayRadius = NoteMotion.RingRadius + .72;
    internal const float ScreenScale = .261f / MetersPerUnit * (float)(NoteMotion.RingRadius / DisplayRadius);
    private static readonly IBrush[] DifficultyColors = [Cyan, Cyan, Mint, Brush.Parse("#FFAC35"),
        Brush.Parse("#EE436A"), Brush.Parse("#9844D7"), Brush.Parse("#CF91FF"), Red];

    internal static void DrawCover(DrawingContext dc, IImage cover, Rect target)
    {
        var (w, h) = cover.Size;
        var edge = Math.Min(w, h);
        dc.DrawImage(cover, new((w - edge) / 2, (h - edge) / 2, edge, edge), target);
    }

    internal static void DrawSong(DrawingContext dc, Chart chart, IImage? cover, IImage score)
    {
        var accent = DifficultyColors[Math.Clamp(chart.Difficulty, 0, DifficultyColors.Length - 1)];
        dc.DrawRectangle(accent, null, new(0, 0, 992, 364), 18, 18);
        dc.DrawRectangle(Shell, null, new(10, 10, 344, 344), 12, 12);
        DrawJacket(dc, chart, cover);
        dc.DrawRectangle(Display, null, new(364, 10, 618, 86), 12, 12);
        dc.DrawRectangle(Shell, null, new(758, 10, 224, 86), 12, 12);
        Label(dc, chart.DifficultyName.ToUpperInvariant(), 561, 53, 65, Brushes.White, 368);
        Label(dc, "Lv " + chart.Level, 870, 53, 68, Display, 207);
        dc.DrawRectangle(Display, null, new(364, 105, 618, 89), 12, 12);
        Label(dc, chart.Title, 673, 149, 61, Brushes.White, 595);
        dc.DrawImage(score, ScoreArea.ToRect(1));
    }

    internal static readonly PixelRect JacketArea = new(19, 19, 326, 326);
    internal static readonly PixelRect ScoreArea = new(364, 203, 618, 151);

    internal static void DrawJacket(DrawingContext dc, Chart chart, IImage? cover)
    {
        var jacket = JacketArea.ToRect(1);
        if (cover != null)
        {
            dc.FillRectangle(Shell, jacket);
            DrawCover(dc, cover, jacket);
            return;
        }
        var accent = DifficultyColors[Math.Clamp(chart.Difficulty, 0, DifficultyColors.Length - 1)];
        dc.FillRectangle(Display, jacket);
        dc.DrawEllipse(accent, null, new(151, 232), 47, 34);
        dc.FillRectangle(accent, new(181, 98, 17, 136));
        dc.FillRectangle(accent, new(181, 98, 78, 31));
    }

    internal static void DrawScore(DrawingContext dc, PlaybackSession session)
    {
        dc.FillRectangle(DifficultyColors[Math.Clamp(session.Chart.Difficulty, 0, DifficultyColors.Length - 1)],
            ScoreArea.ToRect(1));
        dc.DrawRectangle(Display, null, new(364, 203, 389, 151), 12, 12);
        dc.DrawRectangle(Display, null, new(762, 203, 220, 151), 12, 12);
        Label(dc, "达成率", 559, 235, 40, Shell);
        Label(dc, session.Achievement.DisplayText, 559, 304, 86, Yellow, 372);
        Label(dc, "COMBO", 872, 235, 40, Shell);
        Label(dc, session.Combo.ToString(), 872, 304, 89, Cyan, 203);
    }

    private static void Label(DrawingContext dc, string value, double x, double y, double size, IBrush color, double width = double.PositiveInfinity)
    {
        var label = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Bahnschrift, Segoe UI, Microsoft YaHei UI, PingFang SC, Heiti SC", weight: FontWeight.Bold), size, color);
        var scale = Math.Min(1, width / label.Width);
        using var transform = dc.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, y));
        dc.DrawText(label, new(-label.Width / 2, -label.Height / 2));
    }
}
