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
    public static string AssetDirectory(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static string FilePath => Path.Combine(DataDirectory, "settings.json");
    public string? LastSong { get; set; }
    public double MusicVolume { get; set; } = .7;
    public double SoundVolume { get; set; } = .55;
    public decimal VisualOffsetMs { get; set; }
    public bool SoundEnabled { get; set; } = true;
    public double TapSpeed { get; set; } = 7.5;
    public double TouchSpeed { get; set; } = 7.5;
    public bool ShowSensors { get; set; } = true;
    public bool HighlightContacts { get; set; } = true;
    public bool ShowHandMarkers { get; set; } = true;
    public bool ShowHandTrails { get; set; } = true;
    public bool CelebrateEnding { get; set; } = true;
    [JsonConverter(typeof(JsonStringEnumConverter<ViewLayout>))]
    public ViewLayout Layout { get; set; } = ViewLayout.Dual;
    public CameraSettings Camera { get; set; } = new();
    public string? InputLogPath { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
            var settings = json.Deserialize<AppSettings>() ?? new();
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                !json.RootElement.TryGetProperty(nameof(Layout), out _) &&
                json.RootElement.TryGetProperty("ThirdPerson", out var legacy) &&
                legacy.ValueKind is JsonValueKind.True or JsonValueKind.False)
                settings.Layout = legacy.GetBoolean() ? ViewLayout.ThirdPerson : ViewLayout.Flat;
            if (!Enum.IsDefined(settings.Layout)) settings.Layout = ViewLayout.Dual;
            settings.Camera ??= new();
            return settings;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
