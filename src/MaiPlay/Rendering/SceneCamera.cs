using System.Numerics;
using Avalonia;

namespace MaiPlay.Rendering;

/// <summary>在手位测试中独立校验算法的正交投影。</summary>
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

    public Vector3 Project(Vector3 p) => _origin + Scale * new Vector3(
        Vector3.Dot(p, _right), -Vector3.Dot(p, _up), Vector3.Dot(p, _eye));

    private const float PlayZoom = .70f;

    public Matrix Panel(float depth = 0)
    {
        var origin = Project(PanelSpace.World(new(0, 0, depth)));
        var down = Project(PanelSpace.World(new(0, -1, depth))) - origin;
        return new(_right.X * Scale, -_up.X * Scale, down.X, down.Y, origin.X, origin.Y);
    }
}
