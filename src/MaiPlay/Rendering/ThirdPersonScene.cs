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

    private Avalonia.Media.Imaging.Bitmap? _cover;

    public void LoadCover(string directory)
    {
        _cover?.Dispose();
        _cover = null;
        foreach (var name in new[] { "jacket", "cover", "bg" })
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg" })
            {
                var path = Path.Combine(directory, name + extension);
                if (!File.Exists(path)) continue;
                try
                {
                    using var file = File.OpenRead(path);
                    _cover = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(file, 512);
                    return;
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"无法加载封面 {path}: {ex}"); }
            }
    }

    public ThirdPersonScene() => Reset();
    public void Reset() => (_yaw, _pitch, _zoom) = (.92f, .16f, SceneCamera.PlayZoom);
    public void Rotate(Vector delta)
    {
        _yaw = MathF.IEEERemainder(_yaw - (float)delta.X * .008f, MathF.Tau);
        _pitch = Math.Clamp(_pitch + (float)delta.Y * .007f, -.12f, .86f);
    }
    public void Zoom(double delta) => _zoom = Math.Clamp(_zoom * MathF.Pow(1.12f, (float)delta), SceneCamera.WideZoom, 1.16f);

    public void Draw(DrawingContext context, Size size, PlayerMotion motion, PlaybackSession session, double time, Action<DrawingContext> drawChart, double ending)
    {
        var camera = new SceneCamera(size, _yaw, _pitch, _zoom);
        var turn = (float)Math.Clamp((ending - AllPerfect.TitleDuration) / AllPerfect.TurnDuration, 0, 1);
        turn = turn * turn * (3 - 2 * turn);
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
            CabinetModel.Draw(context, camera, session, _cover);
            DrawScreen(context, camera, drawChart, ending);
        }
        if (camera.FromAbove)
        {
            using var floor = context.PushTransform(camera.Horizontal(-5.06f));
            for (int side = -1; side <= 1; side += 2)
                context.DrawEllipse(FootShadow, null, new(side * 1.15, PlayerMotion.StanceDepth - .25), .76, .57);
        }
        var angle = _yaw - MathF.CopySign(MathF.PI, _yaw);
        _mesh.Begin(size, turn == 0 ? camera : new SceneCamera(camera, angle * turn));
        var pose = motion.At(time);
        if (ending >= AllPerfect.LaughStart) PlayerModel.DrawLaugh(_mesh, ending - AllPerfect.LaughStart);
        else PlayerModel.Draw(_mesh, ending < 0 ? pose : PlayerModel.Rest(pose, (float)(ending / .32)));
        _mesh.Draw(context);
    }

    internal static void DrawScreen(DrawingContext context, SceneCamera camera, Action<DrawingContext> drawChart, double ending = -1)
    {
        // 在机柜面板坐标中裁到内沿，投影变换同时作用于屏幕与谱面。
        using var panel = context.PushTransform(camera.Panel());
        using var clip = context.PushGeometryClip(Screen);
        using (context.PushTransform(Matrix.CreateScale(1 / 4.8, 1 / 4.8)))
            drawChart(context);
        if (ending is >= 0 and < AllPerfect.TitleDuration)
        {
            using var perspective = context.PushTransform(camera.ScreenPerspective());
            using var chart = context.PushTransform(Matrix.CreateScale(1 / 4.8, 1 / 4.8));
            AllPerfect.Draw(context, ending);
        }
    }

    public void Dispose() { _cover?.Dispose(); _cover = null; _mesh.Dispose(); }
}
