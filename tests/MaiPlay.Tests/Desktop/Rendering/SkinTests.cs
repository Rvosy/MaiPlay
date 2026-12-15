using System.Buffers.Binary;
using System.IO.Compression;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Skins;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class SkinTests
{
    [Fact]
    public void UnsafeZipPathsAreRejectedWithoutWritingFiles()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "skin.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) zip.CreateEntry("../escape.png");
        var error = Assert.Throws<InvalidDataException>(() => SkinLibrary.Load(path));
        Assert.Contains("../escape.png", error.Message);
    }

    [AvaloniaFact]
    public void MissingHoldOnFallsBackButMissingVariantsDoNot()
    {
        using var temp = new TemporaryDirectory();
        using var image = new RenderTargetBitmap(new PixelSize(2, 2));
        image.Save(Path.Combine(temp.Directory.CreateSubdirectory("TapSkins").FullName, "tap.png"));
        image.Save(Path.Combine(temp.Directory.CreateSubdirectory("HoldSkins").FullName, "hold.png"));
        using var skin = SkinLibrary.Load(temp.Path);
        Assert.Same(skin.Get("HoldSkins/hold.png"), skin.Get("HoldSkins/hold_on.png"));
        Assert.Null(skin.Get("TapSkins/tap_each.png"));
        Assert.Null(skin.Get("HoldSkins/hold_each_on.png"));
        Assert.Null(skin.Get("TouchSkins/touch_break.png"));
    }

    [Fact]
    public void BreakOverridesEachWhileExRemainsAnOverlay()
    {
        var note = new ChartNote { IsEach = true, IsBreak = true, IsEx = true, IsStar = true, IsDoubleStar = true };
        Assert.Equal("StarSkins/star_break_double.png", SkinSprites.Tap(note));
        Assert.Equal("StarSkins/star_ex_double.png", SkinSprites.Ex(note));
        Assert.Equal("HoldSkins/hold_break_on.png", SkinSprites.Hold(note, true, false));
        Assert.Equal("HoldSkins/hold_off.png", SkinSprites.Hold(note, true, true));
        Assert.Equal("TouchSkins/touch_break_point.png", SkinSprites.TouchPoint(note));
        Assert.Equal("NoteGuideSkins/Hold_Break_End.png", SkinSprites.HoldEnd(note));
        var each = note with { IsBreak = false };
        Assert.Equal("NoteGuideSkins/Hold_Each_End.png", SkinSprites.HoldEnd(each));
        Assert.Equal("TouchSkins/touch_point_each.png", SkinSprites.TouchPoint(each));
    }

    [Theory]
    [InlineData(4, false, "无法解码")]
    [InlineData(24, false, "不是 PNG 文件")]
    [InlineData(24, true, "尺寸过大")]
    public void InvalidPngReportsTheResourceAndCause(int length, bool oversized, string reason)
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "skin.zip");
        var header = new byte[length];
        if (oversized)
        {
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(header, 0);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16, 4), 1_000_000);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), 1_000_000);
        }
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var output = zip.CreateEntry("TapSkins/tap.png").Open()) output.Write(header);
        var error = Assert.Throws<InvalidDataException>(() => SkinLibrary.Load(path));
        Assert.Contains("TapSkins/tap.png", error.Message);
        Assert.Contains(reason, error.Message);
    }
}
