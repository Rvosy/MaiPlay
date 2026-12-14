using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Egl;

namespace MaiPlay.Rendering;

/// <summary>独立离屏上下文，窗口和无窗口渲染走同一条路径。每次绘制后恢复调用方的上下文。</summary>
internal sealed class GraphicsContext : IDisposable
{
    private readonly EglDisplay? _display;
    private readonly EglContext? _egl;
    private readonly nint _mac;
    private bool _disposed;
    internal GlInterface Gl { get; }
    internal IGlContext? Share() => _egl is { CanCreateSharedContext: true } ? _egl.CreateSharedContext(null) : null;

    public GraphicsContext()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                // kCGLPFAOpenGLProfile, kCGLOGLPVersion_3_2_Core, kCGLPFAAllowOfflineRenderers
                Check(CGLChoosePixelFormat([99, 0x3200, 96, 0], out var format, out _));
                try { Check(CGLCreateContext(format, 0, out _mac)); }
                finally { CGLReleasePixelFormat(format); }
                using var active = Activate();
                Gl = new GlInterface(new GlVersion(GlProfileType.OpenGL, 3, 2),
                    name => NativeLibrary.TryGetExport(OpenGL.Value, name, out var ptr) ? ptr : 0);
            }
            else
            {
                _display = new EglDisplay(new EglDisplayCreationOptions
                {
                    Egl = OperatingSystem.IsWindows() ? new EglInterface(ResolveAngle) : new EglInterface(),
                    SupportsContextSharing = OperatingSystem.IsWindows(),
                    SupportsMultipleContexts = true,
                    GlVersions = [new GlVersion(GlProfileType.OpenGLES, 3, 0)]
                });
                _egl = _display.CreateContext(null);
                Gl = _egl.GlInterface;
            }
        }
        catch { Dispose(); throw; }
    }

    internal IDisposable Activate()
    {
        if (_egl != null) return _egl.MakeCurrent();
        var previous = CGLGetCurrentContext();
        Check(CGLSetCurrentContext(_mac));
        return new Restore(previous);
    }

    private sealed class Restore(nint previous) : IDisposable
    {
        public void Dispose() => Check(CGLSetCurrentContext(previous));
    }

    private static void Check(int error)
    {
        if (error != 0) throw new OpenGlException($"CGL 错误 {error}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_mac != 0) CGLReleaseContext(_mac);
        _egl?.Dispose();
        _display?.Dispose();
    }

    // Avalonia 随包的 ANGLE 通过 EGL_GetProcAddress 提供 EGL 函数。
    [DllImport("av_libglesv2.dll", EntryPoint = "EGL_GetProcAddress", ExactSpelling = true)]
    private static extern nint ResolveAngle(string name);

    private const string Library = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
    private static readonly Lazy<nint> OpenGL = new(() => NativeLibrary.Load(Library));
    [DllImport(Library)] private static extern int CGLChoosePixelFormat(int[] attributes, out nint format, out int count);
    [DllImport(Library)] private static extern void CGLReleasePixelFormat(nint format);
    [DllImport(Library)] private static extern int CGLCreateContext(nint format, nint share, out nint context);
    [DllImport(Library)] private static extern nint CGLGetCurrentContext();
    [DllImport(Library)] private static extern int CGLSetCurrentContext(nint context);
    [DllImport(Library)] private static extern void CGLReleaseContext(nint context);
}
