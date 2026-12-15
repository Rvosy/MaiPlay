using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class CameraTests
{
    [AvaloniaTheory]
    [InlineData(.78f, .19f, .7f)]
    [InlineData(-.9f, .65f, 1.1f)]
    [InlineData(.3f, .3f, .25f)]
    public void CabinetScreenClipsMissedNotesToTheProjectedCircle(float yaw, float pitch, float zoom)
    {
        var camera = new CameraSettings { Yaw = yaw, Pitch = pitch, Distance = 14.5f / zoom };
        var session = new PlaybackSession(SimaiParser.ParseChart("(120){4}1,2,E", first: 1), PlayMode.Algorithm);
        using var scene = new ReplayScene();
        byte[] Frame(double? coordinate)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(800, 480));
            using (var context = bitmap.CreateDrawingContext())
                scene.Draw(context, new Size(800, 480), ViewLayout.ThirdPerson, camera,
                    null, session, false, null, 0, dc =>
                {
                    if (coordinate is not { } d) return;
                    // 肩后视角会被角色挡住一侧，在四个象限放置同一音符。
                    foreach (int x in new[] { -1, 1 })
                    foreach (int y in new[] { -1, 1 })
                        dc.DrawEllipse(Avalonia.Media.Brushes.White, null, new(x * d, y * d), .4, .4);
                }, -1);
            Assert.Null(scene.Failure);
            return Frames.Pixels(bitmap);
        }

        var blank = Frame(null);
        // 判定线外的星头仍然可见，越过玻璃圆周的部分由圆屏网格裁掉。
        Assert.False(blank.SequenceEqual(Frame(3.4)));
        Assert.False(blank.SequenceEqual(Frame(3.7)));
        AssertSameScene(blank, Frame(4.3));
    }

    // ANGLE 在相同场景的重复绘制中偶尔会出现一个色阶的舍入差异。
    private static void AssertSameScene(byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
            if (expected[i] != actual[i]) Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, 1);
    }

    [AvaloniaFact]
    public void PlannedSweepReconstructsTheSameFrameAfterViewChangesAndBackwardSeek()
    {
        var chart = SimaiParser.ParseChart("(180){#0.061}2,3,4,1/5,8,7,6,1h[#0.5]/5h[#0.5],E", first: 1.003);
        var replay = HumanPlanner.Plan(chart).Replay;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var field = new GameView { Chart = chart, Session = session, HandReplay = replay, Buttons = new(replay.Events) };
        var host = new Window { Content = field, Width = 640, Height = 400, SystemDecorations = SystemDecorations.None };
        host.Show();
        try
        {
            host.UpdateLayout();
            byte[] Draw(ViewLayout layout)
            {
                field.Layout = layout;
                field.Time = session.Time;
                using var image = new RenderTargetBitmap(new PixelSize(640, 400));
                image.Render(host);
                Assert.Null(field.RenderFailure);
                return Frames.Pixels(image);
            }

            session.Advance(1.205);
            Assert.True(field.HasHandMotion);
            Assert.True(session.DXScore > 0);
            var state = (session.Time, session.DXScore, session.Combo, session.InputHistory.Count);
            var motion = PlayerMotion.ForReplay(replay);
            var pose = motion.At(state.Time);
            var frames = Enum.GetValues<ViewLayout>().ToDictionary(layout => layout, Draw);
            session.Advance(session.FinishTime);
            Assert.Equal(session.MaximumDXScore, session.DXScore);
            Draw(ViewLayout.Dual);
            session.Seek(state.Time);
            foreach (var (layout, frame) in frames.Reverse())
                if (layout == ViewLayout.Flat) Assert.Equal(frame, Draw(layout));
                else AssertSameScene(frame, Draw(layout));
            Assert.Equal(pose, motion.At(session.Time));
            Assert.Equal(state, (session.Time, session.DXScore, session.Combo, session.InputHistory.Count));
        }
        finally { host.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(720, 524)]
    [InlineData(1280, 720)]
    [InlineData(720, 1440)]
    public void PortraitInsetKeepsItsAspectAndStaysInsideThePlayfield(double width, double height)
    {
        var size = new Size(width, height);
        var camera = new CameraSettings { InsetPortrait = true, InsetX = .25, InsetY = .2 };
        var original = camera.Inset(size);
        camera.ResizeInset(size, original, new Vector(0, -30));
        var smaller = camera.Inset(size);
        Assert.True(smaller.Height < original.Height);
        Assert.Equal(original.Left, smaller.Left, 6);
        Assert.Equal(original.Top, smaller.Top, 6);
        camera.MoveInset(size, smaller, new Vector(width, height));
        var moved = camera.Inset(size);
        Assert.Equal(width - 10, moved.Right, 6);
        Assert.Equal(height - 10, moved.Bottom, 6);
        camera.ResizeInset(size, moved, new Vector(width, height));
        var resized = camera.Inset(size);
        Assert.Equal(9d / 16, resized.Width / resized.Height, 6);
        Assert.True(new Rect(size).Contains(resized));
    }

    [AvaloniaFact]
    public void ThirdPersonCameraChangesOnlyTheImageDuringPlayback()
    {
        var directory = TestFiles.Sample("HandReplay");
        var chart = SimaiParser.LoadSong(directory).Charts.Single();
        var log = InputLog.Load(Path.Combine(directory, "hands.json"));
        var session = new PlaybackSession(chart, PlayMode.Algorithm, log.Events);
        session.Advance(3.02);
        var before = (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count);
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        Assert.Empty(skin.Warnings);
        var field = new GameView { Chart = chart, Session = session, HandReplay = log.HandReplay, Time = session.Time, Skin = skin };
        var host = new Window { Content = field, Width = 868, Height = 500, SystemDecorations = SystemDecorations.None };
        host.Show();
        try
        {
            byte[] Draw(string name)
            {
                field.InvalidateVisual();
                host.UpdateLayout();
                using var bitmap = new RenderTargetBitmap(new PixelSize(868, 500));
                bitmap.Render(host);
                Assert.Null(field.RenderFailure);
                Frames.Save(bitmap, $"third-person/{name}.png");
                return Frames.Pixels(bitmap);
            }
            var flat = Draw("flat");
            field.Layout = ViewLayout.ThirdPerson;
            var overShoulder = Draw("third-person");
            session.Seek(0);
            field.Time = 0;
            Draw("third-ready");
            session.Seek(before.Time);
            field.Time = session.Time;
            Assert.Null(field.RenderFailure);
            field.Layout = ViewLayout.FirstPerson;
            Assert.True(field.Camera.Portrait);
            var portrait = Draw("portrait");
            field.Camera.Portrait = false;
            var first = Draw("first-person");
            Assert.False(first.SequenceEqual(portrait));
            field.Layout = ViewLayout.Dual;
            var dual = Draw("dual");
            Assert.False(dual.SequenceEqual(first));
            Assert.False(first.SequenceEqual(overShoulder));
            var inset = field.Camera.Inset(field.Bounds.Size);
            field.Camera.InsetPortrait = true;
            var vertical = field.Camera.Inset(field.Bounds.Size);
            Assert.Equal(9d / 16, vertical.Width / vertical.Height, 6);
            Assert.False(dual.SequenceEqual(Draw("dual-portrait")));
            var corner = vertical.BottomRight - new Vector(8, 8);
            host.MouseDown(corner, MouseButton.Left);
            host.MouseMove(corner + new Vector(30, 60));
            host.MouseUp(corner + new Vector(30, 60), MouseButton.Left);
            Assert.True(field.Camera.Inset(field.Bounds.Size).Height > vertical.Height);
            Draw("dual-portrait-large");
            field.Camera.InsetPortrait = false;
            Assert.Equal(inset, field.Camera.Inset(field.Bounds.Size));
            var originalDistance = field.Camera.Distance;
            host.MouseWheel(new Point(field.Bounds.Width / 2, 180), new Vector(0, 1));
            Assert.True(field.Camera.EyeDistance < CameraSettings.DefaultEyeDistance);
            Assert.Equal(originalDistance, field.Camera.Distance);
            host.MouseWheel(inset.Center, new Vector(0, 1));
            Assert.True(field.Camera.Distance < originalDistance);
            host.MouseDown(inset.Center, MouseButton.Right);
            host.MouseMove(inset.Center + new Vector(-35, 10));
            host.MouseUp(inset.Center + new Vector(-35, 10), MouseButton.Right);
            Assert.NotEqual(0, field.Camera.X);
            var handle = new Point(inset.Center.X, inset.Top + 8);
            host.MouseDown(handle, MouseButton.Left);
            host.MouseMove(handle + new Vector(50, 20));
            host.MouseUp(handle + new Vector(50, 20), MouseButton.Left);
            Assert.Equal(10, inset.Left);
            Assert.True(field.Camera.Inset(field.Bounds.Size).Left > inset.Left);
            field.Camera = new CameraSettings();
            field.Layout = ViewLayout.ThirdPerson;
            Assert.False(flat.SequenceEqual(overShoulder));
            field.Camera.Reset(.97f, .25f, 17);
            var wide = Draw("wide");
            using (var cover = new Bitmap(Path.Combine(AppSettings.DefaultSkinPath, "TapSkins", "tap.png")))
            {
                field.Cover = cover;
                Assert.False(wide.SequenceEqual(Draw("cover")));
                field.Cover = null;
                AssertSameScene(wide, Draw("no-cover"));
            }
            field.Camera.Reset();
            field.Time = session.FinishTime;
            field.Ending = .5;
            Assert.False(overShoulder.SequenceEqual(Draw("all-perfect")));
            field.Ending = AllPerfect.TitleDuration + .4;
            var turning = Draw("turning");
            field.Ending = AllPerfect.LaughStart - .9;
            var facing = Draw("facing");
            Assert.False(turning.SequenceEqual(facing));
            field.Ending = AllPerfect.LaughStart - .01;
            AssertSameScene(facing, Draw("waiting"));
            field.Ending = AllPerfect.LaughStart + .18;
            Assert.False(facing.SequenceEqual(Draw("laugh-start")));
            field.Ending = AllPerfect.LaughStart + 6.5;
            Assert.False(facing.SequenceEqual(Draw("laughing")));
            field.Ending = -1;
            field.Time = session.Time;
            host.MouseDown(new Point(400, 200), MouseButton.Left);
            host.MouseMove(new Point(620, 244));
            host.MouseUp(new Point(620, 244), MouseButton.Left);
            var rotated = Draw("rotated");
            Assert.False(overShoulder.SequenceEqual(rotated));
            host.MouseWheel(new Point(430, 210), new Vector(0, -9));
            Assert.False(rotated.SequenceEqual(Draw("full-body")));
            host.MouseDown(new Point(560, 240), MouseButton.Left);
            host.MouseMove(new Point(175, 290));
            host.MouseUp(new Point(175, 290), MouseButton.Left);
            host.MouseWheel(new Point(430, 210), new Vector(0, 6));
            var front = Draw("front-play");
            Assert.False(front.SequenceEqual(overShoulder));
            field.Layout = ViewLayout.Flat;
            Assert.True(flat.SequenceEqual(Draw("returned")));
            Assert.Equal(before, (session.Time, session.Completed, session.Missed, session.DXScore, session.InputHistory.Count));
            field.Layout = ViewLayout.ThirdPerson;
            field.Session = new PlaybackSession(chart, PlayMode.AutoPlay);
            Assert.False(field.HasHandMotion);
            field.Session = session;
            field.HandReplay = null;
            Assert.False(field.HasHandMotion);
        }
        finally { host.Close(); }
    }
}
