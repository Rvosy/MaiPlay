using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;

namespace MaiPlay.Tests;

internal static class Frames
{
    private static readonly string? Output = Environment.GetEnvironmentVariable("MAIPLAY_SCREENSHOTS");
    public static bool Export => !string.IsNullOrWhiteSpace(Output);

    // ANGLE 在相同场景的重复绘制中偶尔会出现一个色阶的舍入差异。
    internal static void AssertSameScene(byte[] expected, byte[] actual, int? width = null, bool exact = false)
    {
        Assert.Equal(expected.Length, actual.Length);
        var count = 0;
        var peak = 0;
        var maxAt = 0;
        var xMin = int.MaxValue;
        var yMin = int.MaxValue;
        var xMax = 0;
        var yMax = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            var difference = Math.Abs(expected[i] - actual[i]);
            if (difference == 0 || !exact && difference == 1) continue;
            count++;
            if (difference > peak) (peak, maxAt) = (difference, i);
            if (width is not { } w) continue;
            var (y, x) = Math.DivRem(i / 4, w);
            xMin = Math.Min(xMin, x);
            xMax = Math.Max(xMax, x);
            yMin = Math.Min(yMin, y);
            yMax = Math.Max(yMax, y);
        }
        if (count == 0) return;
        var bounds = width == null ? "" : $"，范围 ({xMin},{yMin})–({xMax},{yMax})";
        Assert.Fail($"{count} 个通道差异超过 {(exact ? 0 : 1)} 个色阶{bounds}，最大差异 {peak}，" +
            $"字节 {maxAt} 由 {expected[maxAt]} 变为 {actual[maxAt]}。");
    }

    public static void Save(Bitmap image, string path)
    {
        if (!Export) return;
        var file = Path.Combine(Output!, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        image.Save(file);
    }

    public static void SaveText(string path, string text)
    {
        if (!Export) return;
        var file = Path.Combine(Output!, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public static byte[] Pixels(Bitmap image, PixelRect? area = null)
    {
        var rect = area ?? new PixelRect(image.PixelSize);
        var stride = rect.Width * 4;
        var pixels = new byte[stride * rect.Height];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { image.CopyPixels(rect, pin.AddrOfPinnedObject(), pixels.Length, stride); }
        finally { pin.Free(); }
        return pixels;
    }
}
