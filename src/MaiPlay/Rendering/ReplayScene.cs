using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal sealed class ReplayScene : IDisposable
{
    private static readonly PlayerPose Ready = new PlayerMotion(new HandReplay([])).At(0);
    // 判定线外仍需容纳完整星头和长条端帽。圆形边界由机台的玻璃网格裁剪。
    internal const double DisplayRadius = 4.8 + .72;
    internal const float ScreenScale = .261f / CabinetAsset.Radius * (float)(4.8 / DisplayRadius);
    private static readonly IBrush ScreenBackground = Brush.Parse("#101F37");
    private readonly CharacterMesh _mesh = new();
    private (Chart Chart, string Score, int Combo)? _songState;
    private readonly float[] _press = new float[8];
    private StageRenderer? _renderer;
    private RenderTargetBitmap? _screen, _song, _score;
    private PlayfieldTexture? _texture;
    private bool _useBitmap;
    private string? _failure;
    internal double IdleTime { get; set; }
    internal string? Failure => _failure;

    private Avalonia.Media.Imaging.Bitmap? _cover;

    public void LoadCover(string directory)
    {
        _songState = null;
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

    public void Draw(DrawingContext dc, Size size, ViewLayout layout, CameraSettings camera,
        PlayerMotion? motion, PlaybackSession? session, bool waiting, ButtonMotion? buttons, double time,
        Action<DrawingContext> drawChart, double ending)
    {
        if (_failure != null) return;
        try
        {
            _renderer ??= new StageRenderer();
            DrawFrame(dc, size, layout, camera, motion, session, waiting, buttons, time, drawChart, ending);
        }
        catch (Exception ex)
        {
            _failure = $"三维场景{(_renderer == null ? "初始化" : "绘制")}失败，已切换到 2D。{ex.Message}";
            System.Diagnostics.Trace.TraceError("{0} {1}", _failure, ex);
            Dispose();
        }
    }

    private void DrawFrame(DrawingContext dc, Size size, ViewLayout layout, CameraSettings camera,
        PlayerMotion? motion, PlaybackSession? session, bool waiting, ButtonMotion? buttons, double time,
        Action<DrawingContext> drawChart, double ending)
    {
        var pose = motion?.At(time) ?? Ready;
        var blink = 0f;
        if (motion == null && (session == null || waiting))
        {
            float breathe = .021f * (float)Math.Sin(IdleTime * 1.8);
            Vector3 rise = Vector3.UnitY * breathe;
            ArmPose Idle(ArmPose arm) => arm with
            {
                Shoulder = arm.Shoulder + rise, Elbow = arm.Elbow + rise,
                Wrist = arm.Wrist + rise * .6f, Palm = arm.Palm + rise * .6f
            };
            pose = pose with { Chest = pose.Chest + rise, Left = Idle(pose.Left), Right = Idle(pose.Right) };
            blink = Math.Clamp(1 - Math.Abs((float)(IdleTime % 4.2) - 3.6f) * 10, 0, 1);
        }
        float turn = 0;
        if (ending >= 0 && layout != ViewLayout.FirstPerson)
        {
            var t = (float)Math.Clamp((ending - AllPerfect.TitleDuration) / AllPerfect.TurnDuration, 0, 1);
            turn = (camera.Yaw - MathF.CopySign(MathF.PI, camera.Yaw)) * t * t * (3 - 2 * t);
            pose = PlayerModel.Rest(pose, (float)(ending / .32));
        }
        _mesh.Build(pose, blink, ending - AllPerfect.LaughStart);

        for (int i = 0; i < _press.Length; i++)
            _press[i] = session?.Mode == PlayMode.Algorithm
                ? buttons?.At(i, time) ?? (session.Inputs.IsButtonOn(i + 1) ? 1 : 0) : 0;

        Bitmap? songUpdate = null;
        var screenTexture = 0;
        PixelRect? songArea = null;
        if (session != null)
        {
            var state = (session.Chart, session.Achievement.DisplayText, session.Combo);
            if (_songState != state)
            {
                if (_songState?.Chart != session.Chart)
                {
                    _song ??= new(new PixelSize(992, 364));
                    using (var song = _song.CreateDrawingContext())
                        CabinetModel.DrawSong(song, session, _cover);
                    songUpdate = _song;
                }
                else
                {
                    var area = CabinetModel.ScoreArea;
                    _score ??= new(area.Size);
                    using (var score = _score.CreateDrawingContext())
                    using (score.PushTransform(Matrix.CreateTranslation(-area.X, -area.Y)))
                        CabinetModel.DrawScore(score, session);
                    songUpdate = _score;
                    songArea = area;
                }
                _songState = state;
            }
            if (!waiting)
            {
                const int resolution = 768;
                void Paint(DrawingContext screen)
                {
                    screen.FillRectangle(ScreenBackground, new Rect(0, 0, resolution, resolution));
                    var scale = resolution / 2d / DisplayRadius;
                    using var chart = screen.PushTransform(Matrix.CreateScale(scale, scale) *
                        Matrix.CreateTranslation(resolution / 2d, resolution / 2d));
                    drawChart(screen);
                }
                if (!_useBitmap)
                {
                    try
                    {
                        if (_texture == null && _renderer!.Share() is { } shared)
                            _texture = new PlayfieldTexture(shared, resolution);
                        screenTexture = _texture?.Draw(Paint) ?? 0;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning("圆屏共享纹理不可用，改用位图上传。{0}", ex);
                        _texture?.Dispose();
                        _texture = null;
                    }
                    _useBitmap = screenTexture == 0;
                }
                if (_useBitmap)
                {
                    _screen ??= new(new PixelSize(resolution, resolution));
                    using var screen = _screen.CreateDrawingContext();
                    Paint(screen);
                }
            }
        }
        var image = _renderer!.Render(size, layout, camera, pose, _mesh, turn, _press,
            session == null || waiting ? null : _screen, session != null, songUpdate, songArea, screenTexture);
        dc.DrawImage(image, new Rect(size));
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _texture = null;
        _useBitmap = false;
        _renderer?.Dispose();
        _renderer = null;
        _songState = null;
        _cover?.Dispose();
        _cover = null;
        _screen?.Dispose();
        _screen = null;
        _score?.Dispose();
        _score = null;
        _song?.Dispose();
        _song = null;
    }
}
