using System.Globalization;
using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>双人机柜。右屏为世界原点，各部件按照片估算比例，不参与接触映射。</summary>
internal static class CabinetModel
{
    public const float Center = -2.26f;
    private const float Left = Center - 4.31f, Right = Center + 4.31f;
    private static readonly IBrush Shell = Brush.Parse("#F1F5FA"), Side = Brush.Parse("#9BAFC7"),
        Bevel = Brush.Parse("#CEDAE7"), Red = Brush.Parse("#FC4143"), DarkRed = Brush.Parse("#AF263B"),
        Black = Brush.Parse("#101522"), Base = Brush.Parse("#282F40"), Display = Brush.Parse("#12213C"),
        Cyan = Brush.Parse("#56D8FF"), Yellow = Brush.Parse("#FFE366"), Mint = Brush.Parse("#48E4BC");
    private static readonly IBrush[] Stripe = [Red, Brush.Parse("#FF9932"), Yellow, Mint, Cyan];
    private static readonly Pen Seam = new(Side, .018);
    private static readonly Pen Grille = new(Base, .025);
    private static readonly Pen Trim = new(Bevel, .13);
    // 传感器坐标与机柜造型使用不同的外键半径。发光键帽中心供落指和绘制共用。
    internal const double ButtonRadius = CabinetGeometry.ButtonFaceRadius;
    internal static readonly Rect ButtonFace = new(-.224, -ButtonRadius - .337 / 2, .448, .337);
    private const double DisplayRadius = 1.04, RimWidth = .058;
    public const double ScreenRadius = DisplayRadius - RimWidth / 2;
    private static readonly Pen Rim = new(Side, RimWidth);
    private static readonly IBrush Shadow = Brush.Parse("#66040D22");
    // 侧视截面用 (深度, 向下高度) 表示。从面板下缘过渡到低音箱上方的内收斜面。
    private static readonly Point[] Lower = [ProfilePoint(1.95f), new(.26, 2.42), new(.27, 2.79),
        new(.23, 3.04), new(.14, 3.26), new(-.20, 3.82)];
    private static readonly IBrush[] LowerColors = [Shell, Brush.Parse("#E9EFF7"), Brush.Parse("#E2EAF4"),
        Brush.Parse("#DBE4EF"), Bevel];

    private static Point ProfilePoint(float down)
    {
        var point = PanelSpace.World(new(0, -down, -.24f));
        return new(point.Z, -point.Y);
    }

    public static void Draw(DrawingContext dc, SceneCamera camera, PlaybackSession session, IImage? cover = null)
    {
        if (camera.FromAbove)
        {
            using var floor = dc.PushTransform(camera.Horizontal(-5.06f));
            dc.DrawRectangle(Black, null, new(Left, 0, 8.62, 3.8), .1, .1);
            dc.DrawRectangle(DarkRed, null, new(Left + .05, .05, 8.52, 3.67), .1, .1);
            for (var i = 0; i < Stripe.Length; i++)
                dc.DrawEllipse(Stripe[i], null, new(Center, 0), 4 - i * .52, 3.5 - i * .43);
            dc.DrawEllipse(Base, null, new(Center, 0), 1.65, 1.44);
            Label(dc, "MAIPLAY", Center, 2.2, .52, Brushes.White);
            dc.DrawEllipse(Shadow, null, new(0, PlayerMotion.StanceDepth - .11), 1.46, .73);
        }

        // 背板垂直，前盖上端后倾。外侧盖、圆形端盖和底座均以同一截面为边界。
        Box(Left, Right, 3.82f, 4.96f, -2.2f, .24f, Base, Black, Base);
        using (dc.PushTransform(camera.Side(camera.FromRight ? Right : Left)))
        {
            var profile = new StreamGeometry();
            using (var g = profile.Open())
            {
                g.BeginFigure(new(-2.2, -3.4), true);
                g.LineTo(ProfilePoint(-3.4f));
                foreach (var p in Lower) g.LineTo(p);
                g.LineTo(new(-2.2, 3.82));
                g.EndFigure(true);
            }
            dc.DrawGeometry(Side, null, profile);
            dc.DrawLine(Trim, new(-.98, -3.04), new(-.25, 3.67));
            dc.DrawRectangle(null, Grille, new(-1.97, 1.64, 1.29, 1.96), .05, .05);
            dc.DrawRectangle(Base, null, new(-.81, 1.86, .075, .24), .03, .03);
            for (var i = 0; i < 7; i++)
                dc.FillRectangle(Base, new(-1.8, 2.7 + i * .094, .92, .032));
            for (var i = 0; i < Stripe.Length; i++)
                dc.FillRectangle(Stripe[i], new(-2.2, -2.96 + i * .24, 1.33 + .05 * i, .245));
        }
        for (var i = Lower.Length - 2; i >= 0; i--)
        {
            var a = Lower[i];
            var b = Lower[i + 1];
            var top = camera.Project(new(0, -(float)a.Y, (float)a.X));
            var delta = camera.Project(new(0, -(float)b.Y, (float)b.X)) - top;
            var front = camera.Plane();
            using var strip = dc.PushTransform(new Matrix(front.M11, front.M12, delta.X, delta.Y, top.X, top.Y));
            dc.FillRectangle(LowerColors[i], new(Left, 0, 8.62, 1.015));
            dc.FillRectangle(Side, new(Center - .38, 0, .76, 1.015));
            if (i < 3) dc.FillRectangle(Black, new(Center - .14, 0, .28, 1.015));
        }
        using (dc.PushTransform(camera.Panel(-.24f)))
        {
            dc.FillRectangle(Bevel, new(Left, -3.4, 8.62, 5.36));
            dc.DrawRectangle(Red, null, new(Left, -2.96, 8.62, 1.28));
            for (var i = 0; i < Stripe.Length; i++)
                dc.FillRectangle(Stripe[i], new(Left + .32, -2.96 + i * .24, 7.98, .25));
            for (var side = -1; side <= 1; side += 2)
            {
                var x = Center + side * 2.26;
                dc.DrawRectangle(Shell, Seam, new(x - 1.88, -1.79, 3.76, 3.76), .12, .12);
                for (var i = 0; i < 7; i++)
                    dc.FillRectangle(Shell, new(Center + side * 4.09 - .13, -2.8 + i * .138, .26, .052));
                dc.DrawRectangle(Black, null, new(x - 1.35, -2.91, 2.7, 1.11), .09, .09);
                dc.DrawRectangle(Display, null, new(x - 1.24, -2.81, 2.48, .91), .05, .05);
                if (side == 1) DrawSong(dc, session, cover);
                else
                {
                    Label(dc, "01   /   READY", x, -2.57, .15, Cyan);
                    Label(dc, "MAIPLAY", x, -2.23, .32, Brushes.White);
                }
                dc.DrawRectangle(Base, null, new(x - .13, 1.52, .26, .29), .06, .06);
                dc.DrawEllipse(Black, Seam, new(x, 1.65), .064, .064);
                for (var i = 0; i < 4; i++)
                {
                    using var vents = dc.PushTransform(Matrix.CreateRotation(i * Math.PI / 2) * Matrix.CreateTranslation(x, 0));
                    dc.DrawLine(new Pen(Bevel, .055), new(1.24, 1.24), new(1.44, 1.44));
                }
            }
        }

        using (dc.PushTransform(camera.Panel(-.24f)))
        {
            dc.DrawRectangle(Bevel, Seam, new(Center - .38, -3.08, .76, 5.04));
            dc.DrawEllipse(Black, Seam, new(Center, -2.51), .14, .14);
            dc.DrawEllipse(Cyan, null, new(Center - .03, -2.54), .034, .034);
            dc.DrawRectangle(Shell, Seam, new(Center - .29, -.64, .58, 1.94), .04, .04);
            dc.DrawRectangle(Black, null, new(Center - .19, -.33, .38, .82), .04, .04);
            dc.FillRectangle(Cyan, new(Center - .12, -.23, .24, .36));
            dc.FillRectangle(Yellow, new(Center - .16, .64, .32, .16));
            dc.FillRectangle(Base, new(Center - .28, 1.02, .56, .1));
            dc.DrawRectangle(Shell, Seam, new(Center - .27, 1.53, .54, .42));
            dc.FillRectangle(Black, new(Center - .14, 1.82, .28, .14));
            dc.DrawEllipse(Red, null, new(Center + .14, -.49), .066, .066);
            dc.DrawEllipse(Cyan, null, new(Center - .14, -.49), .066, .066);
        }

        using (dc.PushTransform(camera.Plane(.24f)))
        {
            dc.DrawRectangle(null, new Pen(Black, .04), new(Center - .4, 3.97, .8, .88));
            for (var side = -1; side <= 1; side += 2)
            {
                Speaker(dc, new(Center + side * 2.26, 4.42), .435);
                dc.DrawRectangle(Black, null, new(Center + side * 4.03 - .12, 4.96, .24, .1), .04, .04);
            }
        }
        Box(Left, Right, -4.26f, -2.99f, -2.2f, -.37f, Red, DarkRed, Red);
        using (dc.PushTransform(camera.Side(camera.FromRight ? Right : Left)))
        {
            dc.DrawEllipse(DarkRed, null, new(-.85, -3.25), .67, .67);
            dc.DrawEllipse(Yellow, null, new(-.85, -3.25), .54, .54);
            dc.DrawEllipse(Red, null, new(-.85, -3.25), .45, .45);
        }
        using (dc.PushTransform(camera.Plane(-.37f)))
        {
            dc.DrawRectangle(Black, null, new(Left + .4, -3.61, 7.82, .57), .12, .12);
            for (var side = -1; side <= 1; side += 2)
                for (var i = -1; i <= 1; i += 2)
                    Speaker(dc, new(Center + side * 2.26 + i * .78, -3.33), .226);
            Label(dc, "MAIPLAY", Center, -3.33, .24, Brushes.White);
        }
        // 圆盘外框从面板凸出，最前端与谱面共面。
        for (var i = 8; i >= 0; i--)
        {
            using var rim = dc.PushTransform(camera.Panel(-.03f * i));
            foreach (var x in Stations)
                dc.DrawEllipse(i == 0 ? Shell : Bevel, i == 0 ? Seam : null, new(x, 0), 1.56, 1.56);
        }
        using var face = dc.PushTransform(camera.Panel());
        foreach (var x in Stations)
        {
            dc.DrawEllipse(Display, Rim, new(x, 0), DisplayRadius, DisplayRadius);
            if (x != 0) Label(dc, "1P", x, 0, .41, Cyan);
            for (var i = 0; i < 8; i++)
            {
                using var key = dc.PushTransform(Matrix.CreateRotation((i + .5) * Math.PI / 4) * Matrix.CreateTranslation(x, 0));
                var pressed = x == 0 && session.Inputs.IsButtonOn(i + 1);
                dc.DrawRectangle(Bevel, Seam, new(-.258, -1.511, .516, .408), .05, .05);
                dc.DrawRectangle(pressed ? Yellow : Cyan, null, ButtonFace, .035, .035);
                dc.FillRectangle(Brushes.White, new(-.18, -1.46, .36, .018));
                dc.DrawEllipse(Side, null, new(.39, -1.22), .029, .029);
            }
        }

        void Box(float left, float right, float top, float bottom, float back, float front, IBrush faceColor, IBrush edge, IBrush lid)
        {
            using (dc.PushTransform(camera.Side(camera.FromRight ? right : left)))
                dc.FillRectangle(edge, new(back, top, front - back, bottom - top));
            using (dc.PushTransform(camera.Horizontal(camera.FromAbove ? -top : -bottom)))
                dc.FillRectangle(camera.FromAbove ? lid : edge, new(left, back, right - left, front - back));
            using (dc.PushTransform(camera.Plane(front)))
                dc.FillRectangle(faceColor, new(left, top, right - left, bottom - top));
        }
    }

    private static ReadOnlySpan<float> Stations => [Center * 2, 0];

    private static void Speaker(DrawingContext dc, Point center, double radius)
    {
        dc.DrawEllipse(Black, Grille, center, radius, radius);
        dc.DrawEllipse(Base, null, center, radius * .78, radius * .78);
        dc.DrawEllipse(Black, null, center, radius * .34, radius * .34);
    }

    private static readonly IBrush[] DifficultyColors = [Cyan, Cyan, Mint, Brush.Parse("#FFAC35"),
        Brush.Parse("#EE436A"), Brush.Parse("#9844D7"), Brush.Parse("#CF91FF"), Red];

    internal static void DrawSong(DrawingContext dc, PlaybackSession session, IImage? cover)
    {
        using var panel = dc.PushTransform(Matrix.CreateScale(.0025, .0025) * Matrix.CreateTranslation(-1.24, -2.81));
        var chart = session.Chart;
        var accent = DifficultyColors[Math.Clamp(chart.Difficulty, 0, DifficultyColors.Length - 1)];
        dc.DrawRectangle(accent, null, new(0, 0, 992, 364), 18, 18);
        dc.DrawRectangle(Shell, null, new(10, 10, 344, 344), 12, 12);
        var jacket = new Rect(19, 19, 326, 326);
        if (cover != null)
        {
            var (w, h) = cover.Size;
            var edge = Math.Min(w, h);
            dc.DrawImage(cover, new((w - edge) / 2, (h - edge) / 2, edge, edge), jacket);
        }
        else
        {
            dc.FillRectangle(Display, jacket);
            Label(dc, "♪", 182, 182, 210, accent);
        }
        dc.DrawRectangle(Display, null, new(364, 10, 618, 86), 12, 12);
        dc.DrawRectangle(Shell, null, new(758, 10, 224, 86), 12, 12);
        Label(dc, chart.DifficultyName.ToUpperInvariant(), 561, 53, 65, Brushes.White, 368);
        Label(dc, "Lv " + chart.Level, 870, 53, 68, Display, 207);
        dc.DrawRectangle(Display, null, new(364, 105, 618, 89), 12, 12);
        Label(dc, chart.Title, 673, 149, 61, Brushes.White, 595);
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
            new Typeface("Bahnschrift, Segoe UI", weight: FontWeight.Bold), size, color);
        var scale = Math.Min(1, width / label.Width);
        using var transform = dc.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, y));
        dc.DrawText(label, new(-label.Width / 2, -label.Height / 2));
    }
}
