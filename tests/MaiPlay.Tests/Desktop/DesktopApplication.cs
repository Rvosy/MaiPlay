using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using MaiPlay.Tests;

[assembly: AvaloniaTestApplication(typeof(DesktopApplication))]

namespace MaiPlay.Tests;

[CollectionDefinition(nameof(DesktopApplication), DisableParallelization = true)]
public sealed class DesktopApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .UseSkia();

    // 带素材条件的测试由 xUnit 决定是否跳过，执行时使用同一 Avalonia 调度器。
    internal static Task RenderAsync(Action render) => HeadlessUnitTestSession
        .GetOrStartForAssembly(typeof(DesktopApplication).Assembly).Dispatch(render, CancellationToken.None);
}

internal sealed class DesktopProfile : IDisposable
{
    private const string Variable = "MAIPLAY_DATA_DIRECTORY";
    private readonly string? _previous = Environment.GetEnvironmentVariable(Variable);
    private readonly TemporaryDirectory _profile = new();
    private MainWindow? _window;
    private Window? _host;

    public DesktopProfile() => Environment.SetEnvironmentVariable(Variable, _profile.Path);
    public DirectoryInfo Directory => _profile.Directory;
    public string SettingsPath => Path.Combine(_profile.Path, "settings.json");
    public MainWindow Window => _window ??= new MainWindow();

    // 让控件套用真实模板，同时避免 Opened 再次读取测试进程的命令行。
    public Window ShowPage(int width = 960, int height = 720)
    {
        var page = Window.Content;
        Window.Content = null;
        _host = new Window
        {
            Width = width, Height = height, Background = Window.Background,
            SystemDecorations = SystemDecorations.None, Content = page
        };
        _host.Show();
        return _host;
    }

    public void Close()
    {
        try { _host?.Close(); }
        finally { _window?.Close(); }
        _host = _window = null;
    }

    public void Dispose()
    {
        try { Close(); }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, _previous);
            _profile.Dispose();
        }
    }
}
