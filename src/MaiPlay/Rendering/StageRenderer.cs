using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.Platform;
using static Avalonia.OpenGL.GlConsts;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

/// <summary>私有离屏帧缓冲。两个相机共用静态机柜、屏幕贴图和本帧角色顶点。</summary>
internal sealed unsafe class StageRenderer : IDisposable
{
    private const int Depth24 = 0x81A6, DynamicDraw = 0x88E8, ClampToEdge = 0x812F;
    private const int IndexBuffer = 0x8893, UnsignedInt = 0x1405, Blend = 0x0BE2, MipmapLinear = 0x2703;
    private const int MaxSamples = 0x8D57, ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9, Nearest = 0x2600;
    private readonly delegate* unmanaged<int, int, int, int, int, void> _multisample;
    private readonly int _samples, _resolve, _resolvedColor;
    private readonly GraphicsContext _context = new();
    private GlInterface Gl => _context.Gl;
    private readonly CabinetAsset _cabinet;
    private readonly Dictionary<int, int> _textures = [];
    private readonly int _framebuffer, _color, _depth, _static, _player, _indices, _program;
    private readonly int _projection, _transform, _material, _press, _isArm, _leftLift, _rightLift, _leftGrip, _rightGrip;
    private readonly delegate* unmanaged<int, int, int, int, int, int, nint, void> _read;
    private readonly delegate* unmanaged<int, int, int, int, int, int, int, int, nint, void> _subImage;
    private readonly delegate* unmanaged<int, void> _mipmap;
    private readonly delegate* unmanaged<int> _error;
    private WriteableBitmap? _image;
    private byte[] _pixels = [];
    internal IGlContext? Share() => _context.Share();

    public StageRenderer()
    {
        try
        {
            using var active = _context.Activate();
            var gl = Gl;
            _read = (delegate* unmanaged<int, int, int, int, int, int, nint, void>)gl.GetProcAddress("glReadPixels");
            _subImage = (delegate* unmanaged<int, int, int, int, int, int, int, int, nint, void>)gl.GetProcAddress("glTexSubImage2D");
            if (_read == null) throw new OpenGlException("无法读取离屏帧缓冲");
            _mipmap = (delegate* unmanaged<int, void>)gl.GetProcAddress("glGenerateMipmap");
            _error = (delegate* unmanaged<int>)gl.GetProcAddress("glGetError");
            var blend = (delegate* unmanaged<int, int, int, int, void>)gl.GetProcAddress("glBlendFuncSeparate");
            if (_subImage == null || blend == null || _mipmap == null || _error == null) throw new OpenGlException("缺少 OpenGL 3.0 渲染接口");
            blend(0x0302, 0x0303, 1, 0x0303); // SRC_ALPHA、ONE_MINUS_SRC_ALPHA，保留不透明背景
            var version = OperatingSystem.IsMacOS() ? "#version 150\n" : "#version 300 es\nprecision highp float;\n";
            _program = gl.CreateProgram();
            Shader(GL_VERTEX_SHADER, version + Vertex);
            Shader(GL_FRAGMENT_SHADER, version + Fragment);
            gl.BindAttribLocationString(_program, 0, "position");
            gl.BindAttribLocationString(_program, 1, "normal");
            gl.BindAttribLocationString(_program, 2, "tint");
            gl.BindAttribLocationString(_program, 3, "uv");
            gl.BindAttribLocationString(_program, 4, "knit");
            var error = gl.LinkProgramAndGetError(_program);
            if (error != null) throw new OpenGlException(error);
            gl.UseProgram(_program);
            _projection = gl.GetUniformLocationString(_program, "camera");
            _transform = gl.GetUniformLocationString(_program, "model");
            _material = gl.GetUniformLocationString(_program, "material");
            _press = gl.GetUniformLocationString(_program, "press");
            _isArm = gl.GetUniformLocationString(_program, "arm");
            _leftLift = gl.GetUniformLocationString(_program, "leftLift");
            _rightLift = gl.GetUniformLocationString(_program, "rightLift");
            _leftGrip = gl.GetUniformLocationString(_program, "leftGrip");
            _rightGrip = gl.GetUniformLocationString(_program, "rightGrip");
            var panel = Vector3.TransformNormal(Vector3.UnitZ, CabinetAsset.Panel);
            gl.Uniform1f(gl.GetUniformLocationString(_program, "sourceTilt"), MathF.Asin(PanelSpace.Normal.Y));
            gl.Uniform1f(gl.GetUniformLocationString(_program, "targetTilt"), MathF.Asin(panel.Y));
            _framebuffer = gl.GenFramebuffer();
            _multisample = (delegate* unmanaged<int, int, int, int, int, void>)gl.GetProcAddress("glRenderbufferStorageMultisample");
            var get = (delegate* unmanaged<int, int*, void>)gl.GetProcAddress("glGetIntegerv");
            if (_multisample != null && gl.IsBlitFramebufferAvailable && get != null)
            {
                int limit;
                get(MaxSamples, &limit);
                _samples = Math.Min(4, limit);
                _resolve = gl.GenFramebuffer();
                _resolvedColor = gl.GenRenderbuffer();
            }
            _color = gl.GenRenderbuffer();
            _depth = gl.GenRenderbuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, _framebuffer);
            gl.Enable(GL_DEPTH_TEST);
            gl.BindVertexArray(gl.GenVertexArray());
            _static = gl.GenBuffer();
            _player = gl.GenBuffer();
            _indices = gl.GenBuffer();
            gl.BindBuffer(IndexBuffer, _indices);
            _cabinet = new CabinetAsset(Texture, vertices => Upload(_static, vertices, GL_STATIC_DRAW));
        }
        catch { _context.Dispose(); throw; }
    }

    private void Shader(int type, string code)
    {
        var shader = Gl.CreateShader(type);
        var error = Gl.CompileShaderAndGetError(shader, code);
        if (error != null) throw new OpenGlException(error);
        Gl.AttachShader(_program, shader);
        Gl.DeleteShader(shader);
    }

    private void Texture(int index, Bitmap image) => Texture(index, image, null);

    private void Texture(int index, Bitmap image, PixelRect? area)
    {
        if (!_textures.TryGetValue(index, out var texture))
            _textures[index] = texture = Gl.GenTexture();
        Gl.BindTexture(GL_TEXTURE_2D, texture);
        Gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, MipmapLinear);
        Gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        Gl.TexParameteri(GL_TEXTURE_2D, 0x2802, ClampToEdge);
        Gl.TexParameteri(GL_TEXTURE_2D, 0x2803, ClampToEdge);
        var size = image.PixelSize;
        int stride = size.Width * 4;
        if (_pixels.Length < stride * size.Height) _pixels = new byte[stride * size.Height];
        fixed (byte* data = _pixels)
        {
            using var destination = new LockedFramebuffer((nint)data, size, stride, image.Dpi, PixelFormat.Rgba8888, null);
            image.CopyPixels(destination, AlphaFormat.Unpremul);
            if (area is { } rect)
                _subImage(GL_TEXTURE_2D, 0, rect.X, rect.Y, size.Width, size.Height, GL_RGBA, GL_UNSIGNED_BYTE, (nint)data);
            else
                Gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, size.Width, size.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, (nint)data);
            _mipmap(GL_TEXTURE_2D);
        }
    }

    private void Upload(int buffer, List<SceneVertex> vertices, int usage)
    {
        Gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        fixed (SceneVertex* data = CollectionsMarshal.AsSpan(vertices))
            Gl.BufferData(GL_ARRAY_BUFFER, vertices.Count * sizeof(SceneVertex), (nint)data, usage);
    }

    private void Bind(int buffer)
    {
        Gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        Attribute(0, 3, 0);
        Attribute(1, 3, 12);
        Attribute(2, 3, 24);
        Attribute(3, 2, 36);
        Attribute(4, 2, 44);
        void Attribute(int index, int size, int start)
        {
            Gl.EnableVertexAttribArray(index);
            Gl.VertexAttribPointer(index, size, GL_FLOAT, 0, sizeof(SceneVertex), start);
        }
    }

    private void Resize(PixelSize size)
    {
        if (_image?.PixelSize == size) return;
        _image?.Dispose();
        _image = new WriteableBitmap(size, new(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
        if (_samples > 1)
        {
            Gl.BindFramebuffer(GL_FRAMEBUFFER, _resolve);
            Attach(_resolvedColor, GL_COLOR_ATTACHMENT0, GL_RGBA8, 0);
            Check();
            Gl.BindFramebuffer(GL_FRAMEBUFFER, _framebuffer);
        }
        Attach(_color, GL_COLOR_ATTACHMENT0, GL_RGBA8, _samples);
        Attach(_depth, GL_DEPTH_ATTACHMENT, Depth24, _samples);
        Check();

        void Check()
        {
            var status = Gl.CheckFramebufferStatus(GL_FRAMEBUFFER);
            if (status != GL_FRAMEBUFFER_COMPLETE) throw new OpenGlException($"离屏帧缓冲不完整 0x{status:X}");
        }
        void Attach(int buffer, int attachment, int format, int samples)
        {
            Gl.BindRenderbuffer(GL_RENDERBUFFER, buffer);
            if (samples > 1) _multisample(GL_RENDERBUFFER, samples, format, size.Width, size.Height);
            else Gl.RenderbufferStorage(GL_RENDERBUFFER, format, size.Width, size.Height);
            Gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, attachment, GL_RENDERBUFFER, buffer);
        }
    }

    public Bitmap Render(Size size, ViewLayout layout, CameraSettings camera, PlayerPose pose,
        CharacterMesh mesh, float turn, float[] presses, Bitmap? chart, bool hasSong,
        Bitmap? songUpdate = null, PixelRect? songArea = null, int screenTexture = 0)
    {
        using var active = _context.Activate();
        var gl = Gl;
        var pixels = PixelSize.FromSize(size, 1);
        gl.BindFramebuffer(GL_FRAMEBUFFER, _framebuffer);
        Resize(pixels);
        if (songUpdate != null) Texture(CabinetAsset.SubScreen, songUpdate, songArea);
        if (chart != null) Texture(CabinetAsset.Screen, chart);
        if (screenTexture != 0)
        {
            gl.BindTexture(GL_TEXTURE_2D, screenTexture);
            _mipmap(GL_TEXTURE_2D);
        }
        gl.Uniform1f(_leftGrip, pose.Left.Targets.Grip.Weight);
        gl.Uniform1f(_rightGrip, pose.Right.Targets.Grip.Weight);
        gl.Uniform1f(_leftLift, _cabinet.FingerLift(pose.Left, presses));
        gl.Uniform1f(_rightLift, _cabinet.FingerLift(pose.Right, presses));
        Upload(_player, mesh.Vertices, DynamicDraw);
        fixed (int* indices = CollectionsMarshal.AsSpan(mesh.Indices))
            gl.BufferData(IndexBuffer, mesh.Indices.Count * sizeof(int), (nint)indices, DynamicDraw);
        gl.ClearColor(.065f, .077f, .095f, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
        var main = new Rect(size);
        bool portrait = camera.Portrait && layout == ViewLayout.FirstPerson;
        // 圆屏对齐窗口中心，右侧信息栏占用的宽度只在取景时补偿。
        var sidebar = Math.Min(camera.SidebarWidth, Math.Max(0, (int)size.Width - 1));
        var available = size.Width - sidebar;
        if (portrait)
        {
            var width = Math.Min(available, size.Height * 9 / 16);
            main = new Rect((size.Width + sidebar - width) / 2, 0, width, size.Height);
        }
        View(main, layout != ViewLayout.ThirdPerson);
        if (layout == ViewLayout.Dual)
        {
            gl.Clear(GL_DEPTH_BUFFER_BIT);
            View(camera.Inset(size), false);
        }
        if (_samples > 1)
        {
            gl.BindFramebuffer(DrawFramebuffer, _resolve);
            gl.BlitFramebuffer(0, 0, pixels.Width, pixels.Height, 0, 0, pixels.Width, pixels.Height, GL_COLOR_BUFFER_BIT, Nearest);
            gl.BindFramebuffer(ReadFramebuffer, _resolve);
        }
        using var target = _image!.Lock();
        int stride = pixels.Width * 4;
        if (target.RowBytes == stride)
            _read(0, 0, pixels.Width, pixels.Height, GL_RGBA, GL_UNSIGNED_BYTE, target.Address);
        else
        {
            if (_pixels.Length < stride * pixels.Height) _pixels = new byte[stride * pixels.Height];
            fixed (byte* src = _pixels)
            {
                _read(0, 0, pixels.Width, pixels.Height, GL_RGBA, GL_UNSIGNED_BYTE, (nint)src);
                for (int y = 0; y < pixels.Height; y++)
                    Buffer.MemoryCopy(src + y * stride, (void*)(target.Address + y * target.RowBytes), target.RowBytes, stride);
            }
        }
        int error = _error();
        if (error != 0) throw new OpenGlException($"OpenGL 错误 0x{error:X}，{gl.Renderer}");
        return _image;

        void View(Rect rect, bool first)
        {
            int w = Math.Max(1, (int)rect.Width), h = Math.Max(1, (int)rect.Height);
            gl.Viewport((int)rect.X, (int)rect.Y, w, h);
            var shift = first && !portrait ? (float)(sidebar / w) : 0;
            var vertical = first ? portrait : layout == ViewLayout.Dual && camera.InsetPortrait;
            var projection = camera.Projection(first, (float)w / h, pose, vertical, shift);
            gl.UniformMatrix4fv(_projection, 1, false, &projection);
            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4fv(_transform, 1, false, &identity);
            gl.Uniform1f(_press, 0);
            gl.Uniform1f(_isArm, 0);
            if (!first && layout == ViewLayout.Dual)
            {
                // 只覆盖当前视口，保留主画面的其余像素。
                gl.Uniform1f(_material, -1);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
            }
            if (first || !camera.HideCabinet)
            {
                Bind(_static);
                foreach (var batch in _cabinet.Batches)
                {
                    float press = batch.Key >= 0 ? presses[batch.Key] : 0;
                    var matrix = batch.Key >= 0 ? _cabinet.Keys[batch.Key].At(press) : identity;
                    gl.UniformMatrix4fv(_transform, 1, false, &matrix);
                    gl.Uniform1f(_press, press);
                    var map = batch.Texture switch
                    {
                        CabinetAsset.Screen when chart == null && screenTexture == 0 => _cabinet.IdleScreen,
                        CabinetAsset.SubScreen when !hasSong => _cabinet.IdleSubScreen,
                        _ => batch.Texture
                    };
                    if (map != CabinetAsset.Solid) gl.BindTexture(GL_TEXTURE_2D,
                        map == CabinetAsset.Screen && screenTexture != 0 ? screenTexture : _textures[map]);
                    gl.Uniform1f(_material, map switch
                    {
                        CabinetAsset.Solid => 0, CabinetAsset.Screen => 2, CabinetAsset.SubScreen => 3, _ => 1
                    });
                    gl.DrawArrays(GL_TRIANGLES, batch.First, batch.Count);
                }
            }
            Bind(_player);
            gl.Uniform1f(_material, 4);
            gl.Uniform1f(_press, 0);
            var rotation = Matrix4x4.CreateRotationY(turn, Vector3.UnitZ * PlayerMotion.StanceDepth);
            gl.UniformMatrix4fv(_transform, 1, false, &rotation);
            if (!first) gl.DrawElements(GL_TRIANGLES, mesh.Arms, UnsignedInt, 0);
            if (!first || turn == 0)
            {
                gl.Uniform1f(_isArm, first ? 2 : 1);
                if (first) gl.Enable(Blend);
                gl.DrawElements(GL_TRIANGLES, mesh.Indices.Count - mesh.Arms, UnsignedInt, mesh.Arms * sizeof(int));
                if (first) gl.Disable(Blend);
            }
        }
    }

    public void Dispose()
    {
        _image?.Dispose();
        // 所有 GL 对象属于同一个未共享上下文，销毁上下文时共同释放。
        _context.Dispose();
    }

    private const string Vertex = """
        in vec3 position, normal, tint;
        in vec2 uv, knit;
        uniform mat4 camera, model;
        uniform float material, arm, sourceTilt, targetTilt, leftLift, rightLift, leftGrip, rightGrip;
        out float opacity;
        out vec3 rgb, n;
        out vec2 tex, stitch;
        void main() {
            if (material < 0.0) {
                gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, .9999, 1.0);
                return;
            }
            vec3 p = position;
            opacity = arm > 1.5 ? 1.0 - smoothstep(1.12, 1.78, uv.x) : 1.0;
            if (material == 4.0) {
                // 只校正靠近操作面的手部。脚底贴住地垫，上身保持算法给定的姿态。
                if (arm > .5) {
                    float depth = dot(p, vec3(0, sin(sourceTilt), cos(sourceTilt)));
                    // 掐键时整手保持面板倾角与键帽高度差，抬手时不能只让触屏指留在原位。
                    float grip = uv.y == 0.0 ? max(leftGrip, rightGrip) : (uv.y < 0.0 ? leftGrip : rightGrip);
                    float wrist = smoothstep(.28, .64, uv.x);
                    float a = (targetTilt - sourceTilt) * (1.0 - mix(smoothstep(.2, 2.0, depth), wrist, grip));
                    p.yz = mat2(cos(a), -sin(a), sin(a), cos(a)) * p.yz;
                    float lift = abs(uv.y) * (uv.y < 0.0 ? leftLift : rightLift);
                    p += vec3(0, sin(targetTilt), cos(targetTilt)) * lift
                        * (1.0 - mix(smoothstep(.19, .43, depth), wrist, grip));
                    // 头戴广角下两侧前臂向画面外延伸，手掌和落点保留原位置。
                    if (arm > 1.5) {
                        p -= normal * (.052 * smoothstep(.32, .72, uv.x));
                        float k = smoothstep(.55, 1.85, uv.x);
                        p.xy += vec2(uv.y * .84, -.28) * k;
                    }
                } else {
                    p.y += .23 * min(0.0, (p.y + 3.0) / 2.06);
                }
            }
            gl_Position = camera * model * vec4(p, 1);
            gl_Position.y *= -1.0;
            rgb = tint;
            n = mat3(model) * normal;
            tex = uv;
            stitch = knit;
            if (material == 2.0 || material == 3.0) tex.y = 1.0 - uv.y;
        }
        """;

    private const string Fragment = """
        in vec3 rgb, n;
        in vec2 tex, stitch;
        in float opacity;
        uniform sampler2D imageMap;
        uniform float material, press;
        out vec4 pixel;
        void main() {
            if (material < 0.0) { pixel = vec4(.095, .115, .145, 1); return; }
            // 画面 Y 轴翻转，半透明前臂忽略朝内的背面，避免同一截面重复混色。
            if (opacity < .01 || (opacity < 1.0 && gl_FrontFacing)) discard;
            vec3 base = rgb;
            if (material > .5 && material < 3.5) {
                vec4 surface = texture(imageMap, tex);
                if (surface.a < .4) discard;
                if (material == 2.0) {
                    // 复用圆屏的缩小贴图，让亮部向附近暗像素轻微散光。
                    vec3 glow = textureLod(imageMap, tex, 3.0).rgb;
                    surface.rgb += .12 * glow * glow * (1.0 - surface.rgb);
                }
                if (material > 1.5) { pixel = vec4(surface.rgb, 1); return; }
                base *= surface.rgb;
            }
            // V 形线圈跟随布片，在远景缩到像素以下时淡出。
            vec2 footprint = fwidth(stitch);
            if (stitch.y > 0.0) {
                float u = abs(fract(stitch.x) - .5);
                float v = fract(stitch.y + 1.15 * u);
                float yarn = sin(6.2831853 * (v + .2)) * .065 - .09 * pow(2.0 * u, 5.0);
                base *= 1.0 + yarn * (1.0 - smoothstep(.28, .85, max(footprint.x, footprint.y)));
            }
            float diffuse = dot(normalize(n), normalize(vec3(-.45,.86,.62)));
            float light = .79 + .27 * diffuse;
            if (material == 4.0) light = .90 + .15 * diffuse;
            pixel = vec4(mix(base * light, vec3(1.0, .78, .24), max(0.0, press)), opacity);
        }
        """;
}
