using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;

namespace MaiPlay.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    public DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("MaiPlay-");
    public string Path => Directory.FullName;
    public void Dispose() => Directory.Delete(recursive: true);
}

internal static class TestFiles
{
    public static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "samples", name);

    private static readonly string Root = FindRoot();
    public static readonly string Skins = Environment.GetEnvironmentVariable("MAIPLAY_SKIN_FIXTURES")
        ?? Path.Combine(Root, ".reference", "MajdataPlay-Skins");
    public static readonly string Charts = Environment.GetEnvironmentVariable("MAIPLAY_CHART_FIXTURES")
        ?? Path.Combine(Root, ".reference", "acceptance");
    public static readonly string? OfficialLibrary = Environment.GetEnvironmentVariable("MAIPLAY_OFFICIAL_CHARTS");

    private static readonly JsonSerializerOptions LogJson = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static InputLog RoundTrip(InputLog input)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "input.json");
        File.WriteAllText(path, JsonSerializer.Serialize(input, LogJson));
        return InputLog.Load(path);
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MaiPlay.slnx"))) return dir.FullName;
        return AppContext.BaseDirectory;
    }
}

internal enum LocalData { Charts, Skins, OfficialLibrary }

internal sealed class LocalDataFactAttribute : FactAttribute
{
    public LocalDataFactAttribute(params LocalData[] sources)
    {
        // 显式指定的路径有误时由测试报错，只有未配置的可选素材才跳过。
        foreach (var source in sources)
        {
            Skip = source switch
            {
                LocalData.Charts when Environment.GetEnvironmentVariable("MAIPLAY_CHART_FIXTURES") is null &&
                    !Directory.Exists(TestFiles.Charts) => "未提供 .reference/acceptance 验收谱面。",
                LocalData.Skins when Environment.GetEnvironmentVariable("MAIPLAY_SKIN_FIXTURES") is null &&
                    !Directory.Exists(TestFiles.Skins) => "未提供 .reference/MajdataPlay-Skins 皮肤包。",
                LocalData.OfficialLibrary when string.IsNullOrWhiteSpace(TestFiles.OfficialLibrary) => "未设置 MAIPLAY_OFFICIAL_CHARTS。",
                _ => null
            };
            if (Skip != null) return;
        }
    }
}
