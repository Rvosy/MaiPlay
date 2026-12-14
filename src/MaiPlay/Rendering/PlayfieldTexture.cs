using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.Skia.Helpers;
using SkiaSharp;
using static Avalonia.OpenGL.GlConsts;

namespace MaiPlay.Rendering;

// 用独立的共享上下文隔离 Skia 和机台的 GL 状态，圆屏纹理直接供两台相机采样。
internal sealed class PlayfieldTexture : Control, IDisposable
{
    private readonly IGlContext _context;
    private readonly GRGlInterface _api;
    private readonly GRContext _gpu;
    private readonly GRBackendTexture _texture;
    private readonly SKSurface _surface;
    private readonly int _id;
    private Action<DrawingContext>? _draw;

    public PlayfieldTexture(IGlContext context, int size)
    {
        _context = context;
        try
        {
            using var active = context.MakeCurrent();
            var gl = context.GlInterface;
            _id = gl.GenTexture();
            gl.BindTexture(GL_TEXTURE_2D, _id);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, size, size, 0, GL_RGBA, GL_UNSIGNED_BYTE, 0);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, 0x2703);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
            gl.TexParameteri(GL_TEXTURE_2D, 0x2802, 0x812F);
            gl.TexParameteri(GL_TEXTURE_2D, 0x2803, 0x812F);
            _api = GRGlInterface.CreateGles(name => gl.GetProcAddress(name)) ?? throw new OpenGlException("无法加载 Skia GLES");
            _gpu = GRContext.CreateGl(_api) ?? throw new OpenGlException("无法创建 Skia GPU 上下文");
            _texture = new(size, size, false, new GRGlTextureInfo(GL_TEXTURE_2D, (uint)_id, GL_RGBA8));
            _surface = SKSurface.Create(_gpu, _texture, GRSurfaceOrigin.TopLeft, SKColorType.Rgba8888)
                ?? throw new OpenGlException("无法创建圆屏绘制表面");
            Measure(new Size(size, size));
            Arrange(new Rect(0, 0, size, size));
        }
        catch { Dispose(); throw; }
    }

    public override void Render(DrawingContext context) => _draw!(context);

    public int Draw(Action<DrawingContext> draw)
    {
        using var active = _context.MakeCurrent();
        _draw = draw;
        try
        {
            DrawingContextHelper.RenderAsync(_surface.Canvas, this).GetAwaiter().GetResult();
            _surface.Canvas.Flush();
            _gpu.Submit(true);
            return _id;
        }
        finally { _draw = null; }
    }

    public void Dispose()
    {
        using (_context.MakeCurrent())
        {
            _surface?.Dispose();
            _texture?.Dispose();
            _gpu?.Dispose();
            _api?.Dispose();
            if (_id != 0) _context.GlInterface.DeleteTexture(_id);
        }
        _context.Dispose();
    }
}
