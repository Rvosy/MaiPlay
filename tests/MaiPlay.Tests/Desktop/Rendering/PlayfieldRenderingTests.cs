using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;
using static MaiPlay.Tests.PlayfieldFrames;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class PlayfieldRenderingTests
{
    [AvaloniaFact]
    public void NoteRangePreservesLongNotesJudgementsAndEarlierFramesAfterSeek()
    {
        var chart = SimaiParser.ParseChart("(120){4}1h[#4],2,3,4,5,6,7,8,2,3,4,5,6,7,8,1,E", first: 1);
        var session = new PlaybackSession(chart, PlayMode.AutoPlay);
        var view = new GameView { Chart = chart, Session = session };
        foreach (var time in new[] { 4.8, 5.28, 6.5, 1.1, 8.2, .5 })
        {
            session.Seek(time);
            view.Time = time;
            var (first, end) = view.NoteRange();
            foreach (var note in chart.Notes)
                if (NoteMotion.AppearTime(note, view.TapSpeed, view.TouchSpeed) <= time && time <= note.EndTime + .35)
                    Assert.InRange(note.Id, first, end - 1);
            if (time == 6.5) Assert.True(first > 0);
            if (time < 5) Assert.True(end < chart.Notes.Count);
        }
        view.Chart = chart with { Notes = chart.Notes.Reverse().ToArray() };
        Assert.Equal((0, chart.Notes.Count), view.NoteRange());
    }

    [AvaloniaFact]
    public void CoverIsCenterCroppedAndDimmedOnlyInsideThePlayfield()
    {
        // 宽图的白色正方形恰好位于中心。拉伸整张图或从一侧裁剪都会露出黑边。
        using var cover = new RenderTargetBitmap(new PixelSize(200, 100));
        using (var dc = cover.CreateDrawingContext())
        {
            dc.FillRectangle(Brushes.Black, new Rect(0, 0, 200, 100));
            dc.FillRectangle(Brushes.White, new Rect(50, 0, 100, 100));
        }
        var chart = SimaiParser.ParseChart("(120)1,E", first: 2);
        var view = new GameView { Chart = chart, Session = new PlaybackSession(chart, PlayMode.AutoPlay) };
        byte[] Draw(string name) => DrawView(view, $"cover/{name}.png", 590, 590);
        var original = Draw("missing");
        view.Cover = cover;
        var covered = Draw("bright");
        int Offset(int x, int y) => (y * 590 + x) * 4;
        foreach (var x in new[] { 95, 495 })
            foreach (var channel in covered.AsSpan(Offset(x, 295), 3))
                Assert.InRange(channel, 65, 105);
        // 同一贴图范围内，圆外保持原色，中心达成率的白字不受遮罩影响。
        Assert.True(original.AsSpan(Offset(95, 95), 4).SequenceEqual(covered.AsSpan(Offset(95, 95), 4)));
        Assert.Contains(Enumerable.Range(290, 24), y => Enumerable.Range(235, 120).Any(x =>
            covered.AsSpan(Offset(x, y), 3).IndexOfAnyExceptInRange((byte)240, byte.MaxValue) < 0));
        view.ShowSensors = true;
        Assert.False(covered.SequenceEqual(Draw("sensors")));
        view.ShowSensors = false;
        view.Cover = null;
        Assert.Equal(original, Draw("cleared"));
    }

    [AvaloniaFact]
    public void TailStillClearsAfterScoringAndSeekRestoresTheSameFrame()
    {
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        var session = SlideDisplayTests.SkipCenter();
        var view = new GameView { Chart = session.Chart, Skin = skin, Session = session, HighlightContacts = false };
        byte[] At(double time)
        {
            session.Seek(time);
            view.Time = time;
            return DrawView(view, $"slide-tail/{time:F3}.png", 590, 590);
        }
        var afterHit = At(1.614);
        // 尾区箭头位于中心下方。两帧都在出判定条之前，计分已经完成。
        var clearing = At(1.622);
        var rows = 590 * 4;
        Assert.False(afterHit.AsSpan(350 * rows, 78 * rows).SequenceEqual(clearing.AsSpan(350 * rows, 78 * rows)));
        Assert.Equal(afterHit, At(1.614));
    }

    [AvaloniaFact]
    public void ApproachSpeedChangesIncomingNotesButNotSlidingStars()
    {
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        var chart = SimaiParser.ParseChart("(120){4},,,,1/3h[2:1]/B5/Ch[2:1]/8-4[2:1],,,,E");
        var incoming = new List<byte[]>();
        foreach (var speed in new[] { 3d, 7.5, 12d })
        foreach (var offset in Frames.Export ? new[] { -.48, -.28, -.1, .2, .6 } : new[] { -.28 })
        {
            var compare = offset == -.28;
            var pixels = RenderFrame(chart, skin, 2 + offset, PlayMode.AutoPlay,
                $"skins/motion/speed-{speed:F1}-offset-{offset:F2}.png", speed, readPixels: compare);
            if (compare) incoming.Add(pixels);
        }
        Assert.False(incoming[0].SequenceEqual(incoming[1]));
        Assert.False(incoming[1].SequenceEqual(incoming[2]));

        var slides = SimaiParser.ParseChart("(120){4}1-5[2:1]*-3[4:1]/4w8[2:1],E");
        byte[] Stars(double speed) => RenderFrame(slides, skin, .8, PlayMode.AutoPlay, $"skins/slide-speed/approach-{speed:F2}.png", speed);
        var baseline = Stars(7.5);
        Assert.Equal(baseline, Stars(.25));
        Assert.Equal(baseline, Stars(20));
    }

    [AvaloniaFact]
    public void NonCentralTouchHoldsRenderWithBuiltinSkin()
    {
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        CheckTouchHolds(skin);
    }

    [AvaloniaFact]
    public void RenderingReplayFeedbackDoesNotChangeGradesOrInputs()
    {
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        CheckReplayFeedback(skin);
    }

    [AvaloniaFact]
    public void HandMarkersAndHighlightsDisappearInAutoAndStayStableOnPause()
    {
        var sample = TestFiles.Sample("HandReplay");
        var chart = SimaiParser.LoadSong(sample).Charts.Single();
        var log = InputLog.Load(Path.Combine(sample, "hands.json"));
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);

        byte[] Draw(PlaybackSession session, string name, bool show, int width = 650, int height = 650)
        {
            var view = new GameView
            {
                Chart = chart, Session = session, HandReplay = log.HandReplay, Time = session.Time, Skin = skin,
                ShowHandMarkers = show, HighlightContacts = show, ShowHandTrails = show
            };
            return DrawView(view, $"hands/{name}.png", width, height);
        }
        var replay = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        replay.Advance(3.02);
        Assert.Equal(Draw(replay, "paused", true), Draw(replay, "paused-again", true));
        foreach (var (width, height) in new[] { (480, 480), (1100, 1100), (1400, 900) })
        {
            var name = $"hand-scale-{width}x{height}";
            var markers = Draw(replay, name, true, width, height);
            Assert.False(markers.SequenceEqual(Draw(replay, name + "-hidden", false, width, height)));
        }
        var auto = new PlaybackSession(chart, PlayMode.AutoPlay);
        auto.Advance(3.02);
        Assert.Equal(Draw(auto, "auto-on", true), Draw(auto, "auto-off", false));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContactColorsFollowBothHandsAcrossTheWholeCenterSensor(bool showSensors)
    {
        HandTrack Press(HandSide hand, double start) => new(hand, [
            new(start, default, [new HandContact("tip", InputChannel.Touch, default, .04)]),
            new(start + .4, default, [])]);
        var replay = new HandReplay([Press(HandSide.Left, 1), Press(HandSide.Right, 1.2)]);
        var session = new PlaybackSession(SimaiParser.ParseChart("(120)1,E", first: 2), PlayMode.Algorithm, replay.Events);
        var view = new GameView { Layout = ViewLayout.Flat, Session = session, HandReplay = replay,
            ShowSensors = showSensors, ShowHandMarkers = false, ShowHandTrails = false };
        view.Measure(new Size(590, 590));
        view.Arrange(new Rect(0, 0, 590, 590));
        using var image = new RenderTargetBitmap(new PixelSize(590, 590));
        (int Red, int Blue) Sample(double time, int x)
        {
            session.Seek(time);
            view.Time = time;
            image.Render(view);
            var pixel = Frames.Pixels(image, new PixelRect(x, 295, 1, 1));
            return image.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? (pixel[2], pixel[0]) : (pixel[0], pixel[2]);
        }
        // C 的原始边界分两块，双手同时按下时整区应只分为一蓝一红两半。
        var idle = Sample(.9, 275);
        var blue = Sample(1.1, 275);
        var red = Sample(1.5, 275);
        // 底色要能辨认按下状态，同时给音符和轨道留出亮度差。
        Assert.InRange(blue.Blue - idle.Blue, 65, 110);
        Assert.InRange(red.Red - idle.Red, 65, 110);
        Assert.Equal(blue, Sample(1.3, 267));
        Assert.Equal(blue, Sample(1.3, 285));
        Assert.Equal(red, Sample(1.3, 305));
        Assert.Equal(red, Sample(1.3, 323));
        Assert.Equal(idle, Sample(1.7, 275));
        view.HighlightContacts = false;
        Assert.Equal(idle, Sample(1.3, 275));
    }
}
