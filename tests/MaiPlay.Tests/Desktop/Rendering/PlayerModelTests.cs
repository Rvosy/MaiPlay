using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class PlayerModelTests
{
    [AvaloniaFact]
    public void AllEightKeyFacesRotateTowardGlassOnTheirOwnHinges()
    {
        var asset = new CabinetAsset((_, _) => { }, _ => { });
        var normal = System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitZ, CabinetAsset.Panel);
        for (int index = 0; index < 8; index++)
        {
            var hinge = asset.Keys[index];
            var radial = System.Numerics.Vector3.Cross(normal, hinge.Axis);
            var center = radial * (float)CabinetModel.ButtonRadius;
            var down = System.Numerics.Vector3.Transform(center, hinge.At(1));
            Assert.InRange(System.Numerics.Vector3.Distance(hinge.Origin,
                System.Numerics.Vector3.Transform(hinge.Origin, hinge.At(1))), 0, .0001f);
            Assert.True(System.Numerics.Vector3.Dot(down - center, normal) < 0);
            Assert.Contains(asset.Batches, b => b.Key == index && b.Count > 0);

            var point = SlidePath.ButtonPosition(index + 1, CabinetGeometry.ButtonRadius);
            var replay = new HandReplay([new(HandSide.Right, [
                new(0, point, [new("finger", InputChannel.Button, default, .035)]), new(1, point, [])])]);
            var pose = PlayerMotion.ForReplay(replay).At(.5);
            var presses = new float[8];
            float up = asset.FingerLift(pose.Right, presses);
            presses[index] = 1;
            float held = asset.FingerLift(pose.Right, presses);
            Assert.Equal(hinge.FaceHeight(1), held, 5);
            Assert.InRange((up - held) * CabinetModel.MetersPerUnit, .0029f, .0032f);
            Assert.Equal(0, asset.FingerLift(pose.Left, presses));
        }
    }

    [AvaloniaFact]
    public void KeyTravelMergesHandsAndReconstructsAfterSeeking()
    {
        var buttons = new ButtonMotion([
            new(1, InputChannel.Button, "4", true, "left"),
            new(1.1, InputChannel.Button, "4", true, "right"),
            new(1.2, InputChannel.Button, "4", false, "left"),
            new(1.3, InputChannel.Button, "4", false, "right"),
            new(2, InputChannel.Button, "8", true),
            new(2, InputChannel.Button, "8", false)]);
        var halfway = buttons.At(3, 1.015);
        Assert.InRange(halfway, .1f, .95f);
        Assert.Equal(1, buttons.At(3, 1.25));
        Assert.InRange(buttons.At(3, 1.32), .1f, .95f);
        Assert.True(buttons.At(3, 1.37) < 0);
        Assert.InRange(Math.Abs(buttons.At(3, 1.6)), 0, .001f);
        Assert.True(buttons.At(7, 2.012) > .1f);
        Assert.Equal(0, buttons.At(7, 1.99));
        Assert.Equal(halfway, buttons.At(3, 1.015));
    }

    [AvaloniaFact]
    public void BothHandsReachUpperButtonsWithFiveRoundedFingers()
    {
        HandTrack Hold(HandSide side, int key)
        {
            var point = SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius);
            return new(side, [new(0, point, [new("finger", InputChannel.Button, default, .035)]), new(1, point, [])]);
        }
        var pose = PlayerMotion.ForReplay(new HandReplay([Hold(HandSide.Left, 8), Hold(HandSide.Right, 1)])).At(.5);
        var mesh = new CharacterMesh();
        foreach (var (arm, side) in new[] { (pose.Left, -1), (pose.Right, 1) })
        {
            mesh.Vertices.Clear();
            mesh.Indices.Clear();
            PlayerModel.DrawArm(mesh, arm, side);
            // 每个圆头末端的截面收为一点，排除掌心内的收口。
            var tips = mesh.Vertices.GroupBy(v => v.Position)
                .Where(g => g.Count() > 2 && System.Numerics.Vector3.Distance(g.Key, arm.Palm) > .14f)
                .Select(g => PanelSpace.Local(g.Key)).ToArray();
            Assert.Equal(5, tips.Length);
            Assert.InRange(tips.Min(t => t.Z), .001f, .045f);
            Assert.All(mesh.Vertices, v => Assert.True(float.IsFinite(v.Normal.LengthSquared())));
        }
        if (!Frames.Export) return;
        mesh.Build(pose);
        using var stage = new StageRenderer();
        var image = stage.Render(new Size(1376, 810), ViewLayout.Dual, new CameraSettings { SidebarWidth = 240 },
            pose, mesh, 0, [1, 0, 0, 0, 0, 0, 0, 1], null, false);
        Frames.Save(image, "third-person/upper-buttons.png");
    }

    [AvaloniaFact]
    public void WristPosesOnLowerKeysAndAcrossPanel()
    {
        var size = new Size(570, 430);
        using var image = new RenderTargetBitmap(new PixelSize(1140, 860));
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        using (var dc = image.CreateDrawingContext())
        {
            dc.FillRectangle(Avalonia.Media.Brushes.DimGray, new Rect(0, 0, 1140, 860));
            for (int i = 0; i < 4; i++)
            {
                var contact = new HandContact("palm", InputChannel.Touch, default, .1);
                HandTrack Track(HandSide side, ChartPoint point) => new(side, [
                    new(1, point, [contact]), new(1.1, point, []), new(1.4, point, [contact]), new(1.5, point, [])]);
                var replay = new HandReplay([
                    Track(HandSide.Left, i >= 2 ? new(.4, -.88) : new(-1.05, -.38)),
                    Track(HandSide.Right, i >= 2 ? new(-.7, .22) : new(-.42, 1.05))]);
                var pose = new PlayerMotion(replay).At(i == 0 ? 0 : 1.05);
                using var offset = dc.PushTransform(Matrix.CreateTranslation((i % 2) * size.Width, (i / 2) * size.Height));
                using var clip = dc.PushClip(new Rect(size));
                var camera = new CameraSettings { Yaw = i == 3 ? -.94f : 1.12f, Pitch = .49f, Distance = 13.3f };
                mesh.Build(pose);
                dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));
            }
        }
        var left = Frames.Pixels(image, new PixelRect(0, 430, 570, 430));
        var right = Frames.Pixels(image, new PixelRect(570, 430, 570, 430));
        Assert.False(left.SequenceEqual(right));
        Frames.Save(image, "third-person/wrists.png");
    }

    [AvaloniaFact]
    public void BentElbowHasAConvexOuterContour()
    {
        // 右手打到右上方外键时，从肩后看手肘外沿不应出现两个凸起。
        var right = new ArmPose(new(1.395f, -.359f, 2.14f), new(1.826f, -.468f, .876f),
            new(.931f, .303f, .242f), new(1.035f, .448f, .047f));
        var left = new ArmPose(new(-.685f, -.359f, 2.14f), new(-.968f, -1.18f, 1.119f),
            new(.194f, -1.014f, .473f), new(.388f, -.969f, .3f));
        var pose = new PlayerPose(new(.355f, -.359f, 2.51f), new(.149f, -2.73f, 2.63f), left, right);
        var size = new Size(300, 280);
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        var camera = new CameraSettings { HideCabinet = true, Yaw = .92f, Pitch = .16f,
            X = right.Elbow.X, Y = right.Elbow.Y, Z = right.Elbow.Z, Distance = 4.1f };
        mesh.Build(pose);
        using var image = new RenderTargetBitmap(new PixelSize(300, 280));
        using (var dc = image.CreateDrawingContext())
            dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));

        var pixels = Frames.Pixels(image);
        int Edge(int y)
        {
            for (int x = 299; x >= 0; x--)
                if (pixels[(y * 300 + x) * 4 + 1] >= 80) return x;
            throw new InvalidOperationException($"手臂未覆盖第 {y} 行");
        }
        // 弧段中点应在弦外，容许 1 像素的抗锯齿误差。
        for (int y = 125; y <= 165; y += 5)
            Assert.True(Edge(y) + 1 >= (Edge(y - 20) + Edge(y + 20)) * .5, $"手肘在第 {y} 行内凹");
    }

    [AvaloniaFact]
    public void PlayerModelRendersFromFrontSideAndBack()
    {
        const float unit = PlayerModel.Unit;
        System.Numerics.Vector3 PointOnModel(float x, float down, float front = 0) =>
            new(x * unit, (468 - down) * unit - 5.06f, 2.13f - front * unit);
        ArmPose Rest(int side) => new(PointOnModel(80 * side, 134), PointOnModel(122 * side, 215, 12),
            PointOnModel(121 * side, 282, 41), PointOnModel(118 * side, 302, 44));
        var pose = new PlayerPose(PointOnModel(0, 134), PointOnModel(0, 307), Rest(-1), Rest(1));
        using var image = new RenderTargetBitmap(new PixelSize(1200, 660));
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh();
        var size = new Size(400, 660);
        using (var dc = image.CreateDrawingContext())
        {
            dc.FillRectangle(Avalonia.Media.Brushes.White, new Rect(0, 0, 1200, 660));
            for (int i = 0; i < 3; i++)
            {
                using var offset = dc.PushTransform(Matrix.CreateTranslation(i * size.Width, 0));
                var target = PointOnModel(0, 234);
                var camera = new CameraSettings { HideCabinet = true, Yaw = (2 - i) * MathF.PI / 2, Pitch = 0,
                    X = target.X, Y = target.Y, Z = target.Z, Distance = 24.5f };
                mesh.Build(pose);
                dc.DrawImage(stage.Render(size, ViewLayout.ThirdPerson, camera, pose, mesh, 0, new float[8], null, false), new Rect(size));
            }
        }
        Frames.Save(image, "third-person/character.png");
        int BlueAt(int x, int y)
        {
            var pixel = Frames.Pixels(image, new PixelRect(x, y, 1, 1));
            return pixel[image.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? 0 : 2];
        }
        Assert.InRange(BlueAt(200, 300), 150, 245); // 奶白腹部
        Assert.InRange(BlueAt(1000, 300), 0, 110); // 背部不能透出腹斑
        Assert.InRange(BlueAt(600, 300), 0, 110); // 侧面手臂
        Assert.InRange(BlueAt(166, 88), 0, 50); // 瞳孔
    }
}
