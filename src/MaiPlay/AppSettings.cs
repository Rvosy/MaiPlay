using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Rendering;

namespace MaiPlay;

public sealed class AppSettings
{
    // 隔离实例和窗口验收可使用独立目录，普通启动沿用本机设置。
    private static string UserDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaiPlay");
    public static string DataDirectory => Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY") is { Length: > 0 } directory
        ? Path.GetFullPath(directory) : UserDirectory;
    internal static string DefaultSkinPath => AssetDirectory("Light2-星鹿");
    public static string AssetDirectory(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static string FilePath => Path.Combine(DataDirectory, "settings.json");
    private static readonly JsonSerializerOptions SaveOptions = new() { WriteIndented = true };
    internal string? LoadWarning { get; private init; }

    public string? LastSong { get; set; }
    public double MusicVolume { get; set; } = .7;
    public double SoundVolume { get; set; } = .55;
    public double BreakVolume { get; set; } = .55;
    public double SlideVolume { get; set; } = .275;
    public double BreakSlideVolume { get; set; } = .275;
    public double ButtonVolume { get; set; } = .4;
    public decimal VisualOffsetMs { get; set; }
    public bool SoundEnabled { get; set; } = true;
    public double TapSpeed { get; set; } = 7.5;
    public double TouchSpeed { get; set; } = 7.5;
    public bool ShowSensors { get; set; } = true;
    public bool HighlightContacts { get; set; } = true;
    public bool ShowHandMarkers { get; set; } = true;
    public bool ShowHandTrails { get; set; } = true;
    public bool OpeningPracticeEnabled { get; set; } = true;
    public decimal OpeningPracticeSeconds { get; set; } = 4;
    public bool CelebrateEnding { get; set; } = true;
    [JsonConverter(typeof(JsonStringEnumConverter<ViewLayout>))]
    public ViewLayout Layout { get; set; } = ViewLayout.Dual;
    public CameraSettings Camera { get; set; } = new();
    public string? InputLogPath { get; set; }

    public static AppSettings Load()
    {
        var path = FilePath;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var settings = json.Deserialize<AppSettings>() ?? throw new JsonException("设置内容为 null。");
            // 旧设置的判定音量沿用为 Note。滑轨原本以一半音量混入。
            if (!json.RootElement.TryGetProperty(nameof(BreakVolume), out _)) settings.BreakVolume = settings.SoundVolume;
            if (!json.RootElement.TryGetProperty(nameof(SlideVolume), out _)) settings.SlideVolume = settings.SoundVolume / 2;
            if (!json.RootElement.TryGetProperty(nameof(BreakSlideVolume), out _)) settings.BreakSlideVolume = settings.SlideVolume;
            if (!json.RootElement.TryGetProperty(nameof(Layout), out _) &&
                json.RootElement.TryGetProperty("ThirdPerson", out var legacy) &&
                legacy.ValueKind is JsonValueKind.True or JsonValueKind.False)
                settings.Layout = legacy.GetBoolean() ? ViewLayout.ThirdPerson : ViewLayout.Flat;
            if (!Enum.IsDefined(settings.Layout)) settings.Layout = ViewLayout.Dual;
            settings.Camera ??= new();
            return settings;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new() { LoadWarning = $"无法读取设置 {path}，本次使用默认值且不保存更改。{e.Message}" };
        }
    }

    public void Save()
    {
        if (LoadWarning != null) return;
        var path = FilePath;
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = Path.Combine(directory.FullName, Path.GetRandomFileName());
        var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) JsonSerializer.Serialize(stream, this, SaveOptions);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning($"无法清理临时设置 {temporary}，{e}"); }
            throw;
        }
    }
}
