using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;

namespace MaiPlay.Tests;

internal static class Frames
{
    private static readonly string? Output = Environment.GetEnvironmentVariable("MAIPLAY_SCREENSHOTS");
    public static bool Export => !string.IsNullOrWhiteSpace(Output);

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
