using System.Text.Json;

namespace MaiPlay;

public sealed class AppSettings
{
    // 实验版只复用已安装资源，最近打开的谱面、输入日志和导入目录独立。
    private static string UserDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaiPlay");
    public static string DataDirectory => Environment.GetEnvironmentVariable("MAIPLAY_DATA_DIRECTORY") is { Length: > 0 } directory
        ? Path.GetFullPath(directory) : Path.Combine(UserDirectory, "HandTechnique");
    public static string AssetDirectory(string name)
    {
        foreach (var root in new[] { AppContext.BaseDirectory, DataDirectory, UserDirectory })
        {
            var path = Path.Combine(root, "Assets", name);
            if (File.Exists(Path.Combine(path, name == "SFX" ? "tap_perfect.wav" : "TapSkins/tap.png"))) return path;
        }
        return Path.Combine(DataDirectory, "Assets", name);
    }

    private static string FilePath => Path.Combine(DataDirectory, "settings.json");
    public string? LastSong { get; set; }
    public double MusicVolume { get; set; } = .7;
    public double SoundVolume { get; set; } = .55;
    public bool SoundEnabled { get; set; } = true;
    public double TapSpeed { get; set; } = 7.5;
    public double TouchSpeed { get; set; } = 7.5;
    public bool ShowSensors { get; set; } = true;
    public bool HighlightContacts { get; set; } = true;
    public bool ShowHandMarkers { get; set; } = true;
    public bool ShowHandTrails { get; set; } = true;
    public bool ThirdPerson { get; set; } = true;
    public string? InputLogPath { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
