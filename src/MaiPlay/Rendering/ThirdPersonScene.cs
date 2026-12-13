using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal sealed class ThirdPersonScene : IDisposable
{
    private readonly CharacterMesh _mesh = new();
    private static readonly EllipseGeometry Screen = new(new Rect(-CabinetModel.ScreenRadius, -CabinetModel.ScreenRadius,
        2 * CabinetModel.ScreenRadius, 2 * CabinetModel.ScreenRadius));
    private static readonly Pen GridLine = new(Brush.Parse("#23262E"), .014);
    private static readonly RadialGradientBrush FootShadow = new()
    {
        GradientStops = new GradientStops { new(Color.Parse("#97000000"), 0), new(Color.Parse("#00000000"), 1) }
    };
    private float _yaw, _pitch, _zoom;

    public ThirdPersonScene() => Reset();
    public void Reset() => (_yaw, _pitch, _zoom) = (.92f, .16f, SceneCamera.PlayZoom);
    public void Rotate(Vector delta)
    {
        _yaw = MathF.IEEERemainder(_yaw - (float)delta.X * .008f, MathF.Tau);
        _pitch = Math.Clamp(_pitch + (float)delta.Y * .007f, -.12f, .86f);
    }
    public void Zoom(double delta) => _zoom = Math.Clamp(_zoom * MathF.Pow(1.12f, (float)delta), SceneCamera.WideZoom, 1.16f);

    public void Draw(DrawingContext context, Size size, PlayerMotion motion, PlaybackSession session, double time, Action<DrawingContext> drawChart)
    {
        var camera = new SceneCamera(size, _yaw, _pitch, _zoom);
        if (_pitch > 0)
        {
            using var floor = context.PushTransform(camera.Horizontal(-5.06f));
            for (var i = -5; i <= 5; i++)
            {
                context.DrawLine(GridLine, new(i, -3), new(i, 7));
                context.DrawLine(GridLine, new(-5, i + 2), new(5, i + 2));
            }
        }
        // 镜头转到机柜背后时淡出遮挡，便于观察正面的双臂动作。
        var opacity = Math.Clamp((1.58f - Math.Abs(_yaw)) / .28f, 0, 1);
        if (opacity > 0)
        {
            using var cabinet = context.PushOpacity(opacity);
            CabinetModel.Draw(context, camera, session);
            DrawScreen(context, camera, drawChart);
        }
        if (camera.FromAbove)
        {
            using var floor = context.PushTransform(camera.Horizontal(-5.06f));
            for (int side = -1; side <= 1; side += 2)
                context.DrawEllipse(FootShadow, null, new(side * 1.15, PlayerMotion.StanceDepth - .25), .76, .57);
        }
        _mesh.Begin(size, camera);
        PlayerModel.Draw(_mesh, motion.At(time));
        _mesh.Draw(context);
    }

    internal static void DrawScreen(DrawingContext context, SceneCamera camera, Action<DrawingContext> drawChart)
    {
        // 在机柜面板坐标中裁到内沿，投影变换同时作用于屏幕与谱面。
        using var panel = context.PushTransform(camera.Panel());
        using var clip = context.PushGeometryClip(Screen);
        using var chart = context.PushTransform(Matrix.CreateScale(1 / 4.8, 1 / 4.8));
        drawChart(context);
    }

    public void Dispose() => _mesh.Dispose();
}
