using System.Numerics;
using Avalonia;

namespace MaiPlay.Rendering;

/// <summary>操作面板以判定圈中心为轴向后倾斜。倾角为侧视图估算值。</summary>
internal static class PanelSpace
{
    private const float Tilt = 12 * MathF.PI / 180;
    private static readonly Matrix4x4 Rotation = Matrix4x4.CreateRotationX(-Tilt);
    public static Vector3 World(Vector3 local) => Vector3.Transform(local, Rotation);
    public static Vector3 Local(Vector3 world) => Vector3.Transform(world, Matrix4x4.Transpose(Rotation));
    public static readonly Vector3 Normal = World(Vector3.UnitZ);
}

/// <summary>正交相机。面板和机柜各表面共用世界坐标投影。</summary>
internal readonly struct SceneCamera
{
    private readonly Vector3 _right, _up, _eye;
    private readonly Vector3 _origin;
    public float Scale { get; }

    public SceneCamera(Size size, float yaw, float pitch, float zoom)
        : this(size, yaw, pitch, Target(yaw, zoom),
            Math.Min((float)size.Width / 4.55f, (float)size.Height / 3.68f) * zoom) { }

    private static Vector3 Target(float yaw, float zoom)
    {
        var wide = Math.Clamp((PlayZoom - zoom) / (PlayZoom - .32f), 0, 1);
        var stage = Vector3.Lerp(new(0, .54f, .94f), new(CabinetModel.Center, -.4f, .8f), wide);
        var orbit = Math.Clamp((Math.Abs(yaw) - 1.05f) / .7f, 0, 1);
        var height = Math.Max(-1.65f, 2.12f - 1.84f / zoom);
        return Vector3.Lerp(stage, new(0, height, PlayerMotion.StanceDepth - .16f), orbit * orbit * (3 - 2 * orbit));
    }

    internal SceneCamera(Size size, float yaw, float pitch, Vector3 center, float scale)
    {
        var (s, c) = MathF.SinCos(yaw);
        var (h, v) = MathF.SinCos(pitch);
        _right = new(c, 0, -s);
        _up = new(-s * h, v, -c * h);
        _eye = new(s * v, h, c * v);
        Scale = scale;
        _origin = new((float)size.Width / 2 - Vector3.Dot(center, _right) * Scale,
            (float)size.Height * .5f + Vector3.Dot(center, _up) * Scale, 0);
    }

    // 将绕站位的模型旋转合并到投影基，保持站位、相机和机柜不动。
    public SceneCamera(SceneCamera camera, float playerYaw)
    {
        var inverse = Matrix4x4.CreateRotationY(-playerYaw);
        _right = Vector3.Transform(camera._right, inverse);
        _up = Vector3.Transform(camera._up, inverse);
        _eye = Vector3.Transform(camera._eye, inverse);
        Scale = camera.Scale;
        var pivot = Vector3.UnitZ * PlayerMotion.StanceDepth;
        _origin = camera.Project(pivot) - Scale * new Vector3(
            Vector3.Dot(pivot, _right), -Vector3.Dot(pivot, _up), Vector3.Dot(pivot, _eye));
    }

    public Vector3 Project(Vector3 p) => _origin + Scale * new Vector3(
        Vector3.Dot(p, _right), -Vector3.Dot(p, _up), Vector3.Dot(p, _eye));

    public Vector3 ViewNormal(Vector3 n) => new(Vector3.Dot(n, _right), Vector3.Dot(n, _up), Vector3.Dot(n, _eye));

    public const float PlayZoom = .70f, WideZoom = .25f;
    public bool FromRight => _eye.X >= 0;
    public bool FromAbove => _eye.Y > 0;

    public Matrix Horizontal(float y)
    {
        var p = Project(new(0, y, 0));
        return new(_right.X * Scale, -_up.X * Scale, _right.Z * Scale, -_up.Z * Scale, p.X, p.Y);
    }

    public Matrix Side(float x)
    {
        var p = Project(new(x, 0, 0));
        return new(_right.Z * Scale, -_up.Z * Scale, 0, _up.Y * Scale, p.X, p.Y);
    }

    public Matrix Plane(float z = 0)
    {
        var p = Project(new(0, 0, z));
        return new(_right.X * Scale, -_up.X * Scale, 0, _up.Y * Scale, p.X, p.Y);
    }

    // 圆屏中心为投影原点，局部 X 向右、Y 向下。按视线方向的深度差缩放屏幕上的字形。
    public Matrix ScreenPerspective()
    {
        var eye = PanelSpace.Local(_eye);
        const double distance = 7;
        return new(1, 0, -eye.X / distance, 0, 1, eye.Y / distance, 0, 0, 1);
    }

    public Matrix Panel(float depth = 0)
    {
        var origin = Project(PanelSpace.World(new(0, 0, depth)));
        var down = Project(PanelSpace.World(new(0, -1, depth))) - origin;
        return new(_right.X * Scale, -_up.X * Scale, down.X, down.Y, origin.X, origin.Y);
    }
}
