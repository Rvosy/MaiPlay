using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace MaiPlay.Rendering;

/// <summary>人物网格单独做深度测试，交叉手臂和身体之间的遮挡由每个像素的深度决定。</summary>
internal sealed class CharacterMesh : IDisposable
{
    private float _samples;
    private WriteableBitmap? _bitmap;
    private int[] _pixels = [];
    private float[] _depth = [];
    private int _width, _height;
    private SceneCamera _camera;
    private static readonly Vector3 Light = Vector3.Normalize(new(-.44f, 1, .48f));

    public void Begin(Size size, SceneCamera camera)
    {
        _camera = camera;
        // 小窗口用超采样平滑边缘。大窗口减少额外采样，避免每帧复制四倍的全屏缓冲。
        _samples = Math.Clamp(1080f / (float)size.Height, 1, 2);
        var width = (int)Math.Ceiling(size.Width * _samples);
        var height = (int)Math.Ceiling(size.Height * _samples);
        if (_bitmap is null || width != _width || height != _height)
        {
            _bitmap?.Dispose();
            _width = width;
            _height = height;
            _pixels = new int[width * height];
            _depth = new float[width * height];
            _bitmap = new(new(width, height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        Array.Clear(_pixels);
        Array.Fill(_depth, float.NegativeInfinity);
    }

    public void Draw(DrawingContext context)
    {
        using (var buffer = _bitmap!.Lock())
        {
            if (buffer.RowBytes == _width * 4)
                Marshal.Copy(_pixels, 0, buffer.Address, _pixels.Length);
            else
                for (var y = 0; y < _height; y++)
                    Marshal.Copy(_pixels, y * _width, buffer.Address + y * buffer.RowBytes, _width);
        }
        context.DrawImage(_bitmap, new Rect(0, 0, _width / _samples, _height / _samples));
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _pixels = [];
        _depth = [];
    }

    // 截面的两个半轴可独立变化。U × V 指向路径起点。
    internal readonly record struct Ring(Vector3 Center, Vector3 U, Vector3 V, Vector3 Color)
    {
        public Vector3 Point(Vector2 dir) => Center + U * dir.X + V * dir.Y;

        public static Ring Interpolate(Ring a, Ring b, Ring c, Ring d, float t)
        {
            Vector3 Curve(Vector3 p, Vector3 q, Vector3 r, Vector3 s) =>
                q + .5f * t * (r - p + t * (2*p - 5*q + 4*r - s + t * (3*(q-r) + s-p)));
            return new(Curve(a.Center, b.Center, c.Center, d.Center),
                Curve(a.U, b.U, c.U, d.U), Curve(a.V, b.V, c.V, d.V), Vector3.Lerp(b.Color, c.Color, t));
        }
    }

    private readonly record struct Vertex(Vector3 Position, Vector3 Color, Vector3 Overlay, float Mask);
    private static readonly Vector2[] Circle = Enumerable.Range(0, 96)
        .Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 96), MathF.Sin(i * MathF.Tau / 96))).ToArray();

    // 由相邻截面求顶点法线，投影后的顶点在相邻三角形之间复用。
    public void Surface(ReadOnlySpan<Ring> controls, int sides, int steps,
        Func<float, Vector2, Vector3, (Vector3 Color, float Mask)>? paint = null,
        Vector3 overlay = default, int blendRoot = 0, Func<float, Vector2, Vector3, Vector3>? sculpt = null)
    {
        Span<Vertex> strip = stackalloc Vertex[sides * 2];
        var total = (controls.Length - 1) * steps;
        var previous = controls[0];
        var row = previous;
        for (int j = 0; j <= total; j++)
        {
            var next = controls[^1];
            if (j + 1 < total)
            {
                int k = (j + 1) / steps;
                next = Ring.Interpolate(controls[Math.Max(0, k - 1)], controls[k], controls[k + 1],
                    controls[Math.Min(k + 2, controls.Length - 1)], (j + 1) % steps / (float)steps);
            }

            int start = (j & 1) * sides, last = sides - start;
            for (int i = 0; i < sides; i++)
            {
                var dir = Circle[i * Circle.Length / sides];
                var along = next.Point(dir) - previous.Point(dir);
                var tangent = dir.X * row.V - dir.Y * row.U;
                if (tangent.LengthSquared() < 1e-12f)
                    tangent = dir.X * (next.V + previous.V) - dir.Y * (next.U + previous.U);
                var normal = Vector3.Normalize(Vector3.Cross(along, tangent));
                var (color, mask) = paint == null ? (row.Color, 0f) : paint(j / (float)steps, dir, row.Color);
                var lighting = Lighting(normal);
                var point = row.Point(dir);
                if (sculpt != null) point = sculpt(j / (float)steps, dir, point);
                strip[start + i] = new(_camera.Project(point) * _samples, lighting.Apply(color),
                    paint == null ? default : lighting.Apply(overlay), mask);
            }
            if (j > 0)
                for (int i = 0; i < sides; i++)
                {
                    int k = (i + 1) % sides;
                    float blend = j <= blendRoot * steps ? _camera.Scale * _samples * .24f : 0;
                    Triangle(strip[last + i], strip[start + i], strip[last + k], blend);
                    Triangle(strip[last + k], strip[start + i], strip[start + k], blend);
                }
            previous = row;
            row = next;
        }
    }

    private readonly record struct LightSample(Vector3 Factor, Vector3 Reflection)
    {
        public Vector3 Apply(Vector3 albedo) =>
            Vector3.Clamp(albedo * Factor + Reflection, Vector3.Zero, new Vector3(255));
    }

    private LightSample Lighting(Vector3 normal)
    {
        var view = _camera.ViewNormal(normal);
        float diffuse = Math.Clamp(.5f + .5f * Vector3.Dot(view, Light), 0, 1);
        float edge = 1 - Math.Clamp(view.Z, 0, 1);
        var bounce = new Vector3(.78f, .64f, .52f);
        var lit = Vector3.Lerp(bounce, new(1.035f, 1.018f, 1.02f), diffuse);
        float rim = edge * edge * (.5f + .5f * normal.Y);
        return new(lit, new Vector3(21, 24, 31) * rim + new Vector3(5, 7, 14) * (diffuse * diffuse * diffuse));
    }

    private void Triangle(in Vertex a, in Vertex b, in Vertex c, float blend)
    {
        var p = a.Position;
        var u = b.Position - p;
        var v = c.Position - p;
        var det = u.X * v.Y - u.Y * v.X;
        if (det >= -.001f) return;
        var x0 = Math.Max(0, (int)(p.X + Math.Min(0, Math.Min(u.X, v.X))));
        var x1 = Math.Min(_width - 1, (int)(p.X + Math.Max(0, Math.Max(u.X, v.X))));
        var y0 = Math.Max(0, (int)(p.Y + Math.Min(0, Math.Min(u.Y, v.Y))));
        var y1 = Math.Min(_height - 1, (int)(p.Y + Math.Max(0, Math.Max(u.Y, v.Y))));
        if (x0 > x1 || y0 > y1) return;

        float dx = v.Y / det, dy = -u.Y / det;
        var rgbU = b.Color - a.Color;
        var rgbV = c.Color - a.Color;
        bool masked = a.Mask > 0 || b.Mask > 0 || c.Mask > 0;
        for (var y = y0; y <= y1; y++)
        {
            var s = (x0 + .5f - p.X) * dx - (y + .5f - p.Y) * v.X / det;
            var t = (x0 + .5f - p.X) * dy + (y + .5f - p.Y) * u.X / det;
            var index = y * _width + x0;
            for (var x = x0; x <= x1; x++, index++, s += dx, t += dy)
            {
                if (s < 0 || t < 0 || s + t > 1) continue;
                var z = p.Z + s * u.Z + t * v.Z;
                float gap = z - _depth[index];
                if (gap <= -blend) continue;
                var color = a.Color + s * rgbU + t * rgbV;
                if (masked)
                {
                    // 插值边界距离而非顶点颜色，保持腹斑弧线平滑。
                    float mix = Math.Clamp(a.Mask + s * (b.Mask - a.Mask) + t * (c.Mask - a.Mask), 0, 1);
                    var overlay = a.Overlay + s * (b.Overlay - a.Overlay) + t * (c.Overlay - a.Overlay);
                    color = Vector3.Lerp(color, overlay, mix);
                }
                if (gap < blend)
                {
                    var pixel = _pixels[index];
                    var other = new Vector3((pixel >> 16) & 255, (pixel >> 8) & 255, pixel & 255);
                    color = Vector3.Lerp(other, color, .5f + .5f * gap / blend);
                }
                if (gap > 0) _depth[index] = z;
                _pixels[index] = unchecked((int)0xff000000) | (int)color.X << 16 | (int)color.Y << 8 | (int)color.Z;
            }
        }
    }
}
