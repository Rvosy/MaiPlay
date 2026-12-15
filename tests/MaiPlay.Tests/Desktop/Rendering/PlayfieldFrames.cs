using Avalonia;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay.Tests;

internal static class PlayfieldFrames
{
    internal static void CheckTouchHolds(SkinPack skin)
    {
        var chart = SimaiParser.ParseChart("(120){4}B2h[#2]/B3h[#2]/E3h[#2]/B6h[#2]/B7h[#2]/E7h[#2],E", first: 1);
        byte[] Draw(double time) => RenderFrame(chart, skin, time, PlayMode.AutoPlay, $"official-touchholds/{skin.Name}-{time:F1}.png");
        var held = Draw(1.2);
        Assert.False(held.SequenceEqual(Draw(.8)));
        Assert.False(held.SequenceEqual(Draw(2.4)));
    }

    internal static void CheckReplayFeedback(SkinPack skin)
    {
        var sample = TestFiles.Sample("Gameplay");
        var chart = SimaiParser.LoadSong(sample).Charts.Single();
        var input = InputLog.Load(Path.Combine(sample, "inputs.json"));
        var session = new PlaybackSession(chart, PlayMode.Algorithm, input.Events);
        double[] times = [1.02, 1.95, 3.15, 4.2, 7.5, 13.25, 14.15, 14.5, 14.9, 17.6, 18.75, 20.1, 21.5, 22.03, 25.1, 25.85];
        foreach (var time in times)
        {
            session.Advance(time);
            var view = new GameView { Chart = chart, Session = session, Time = time, Skin = skin, ShowSensors = true };
            DrawView(view, $"input-feedback/{skin.Name}-{time:F2}.png", readPixels: false);
        }
    }

    internal static byte[] RenderFrame(Chart chart, SkinPack skin, double time, PlayMode mode, string name,
        double speed = 7.5, bool readPixels = true)
    {
        var session = new PlaybackSession(chart, mode);
        session.Advance(time);
        var view = new GameView { Chart = chart, Session = session, Time = time, Skin = skin, TapSpeed = speed, TouchSpeed = speed };
        return DrawView(view, name, readPixels: readPixels);
    }

    internal static byte[] DrawView(GameView view, string name, int width = 900, int height = 900, bool readPixels = true)
    {
        var session = view.Session!;
        var before = (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count);
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(view);
        Assert.Null(view.RenderFailure);
        Assert.Equal(before, (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count));
        Frames.Save(bitmap, "gameplay-validation/" + name);
        return readPixels ? Frames.Pixels(bitmap) : [];
    }
}
