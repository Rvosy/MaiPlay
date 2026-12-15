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
    public void BentWristsLeaveBothGloveEyesVisibleDuringSlideAndHold()
    {
        var chart = SimaiParser.ParseChart("(168){2}1h[#2],7V15[#1.43],,,E", first: 1);
        var motion = PlayerMotion.ForReplay(HumanPlanner.Plan(chart).Replay);
        using var stage = new StageRenderer();
        var mesh = new CharacterMesh { Gloves = true };
        var camera = new CameraSettings { Portrait = false };
        var pose = motion.At(2.22);
        mesh.Build(pose);
        var image = stage.Render(new Size(1560, 900), ViewLayout.FirstPerson, camera, pose, mesh, 0,
            new float[8], null, false);
        Frames.Save(image, "gloves/bent-wrist.png");
        // 分别检查左右手的绿眼圈，避免只露出瞳孔或被腕口整个盖住。
        foreach (int x in new[] { 0, 780 })
        {
            var pixels = Frames.Pixels(image, new PixelRect(x + 100, 100, 580, 470));
            int green = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 1] > pixels[i] + 28 && pixels[i + 1] > pixels[i + 2] + 28)
                    green++;
            Assert.True(green > 680, $"x={x}, green={green}");
        }
    }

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
    public void ScreenSweepEndsWithTheFingerPadOnTheGlassAtTheSectorCentre()
    {
        var asset = new CabinetAsset((_, _) => { }, _ => { });
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){#0.055}1,2,3,4,5,E", first: 1.003));
        PlanAssert.Solved(plan);
        var tail = plan.Strokes[^1];
        var frames = plan.Replay.TrackFor(tail.Hand)!.Frames;
        var last = frames[HandReplay.FrameIndexAt(frames, tail.End) - 1];
        var pose = PlayerMotion.ForReplay(plan.Replay).At(last.Time);
        var arm = tail.Hand == HandSide.Right ? pose.Right : pose.Left;
        Assert.Equal(1, arm.ScreenFingers);
        Assert.Equal(0, asset.FingerLift(arm, new float[8]));
        var hand = HandRig.Solve(arm, tail.Hand == HandSide.Right ? 1 : -1);
        var tip = PanelSpace.Local(hand.Middle.Tip);
        var point = new ChartPoint(tip.X / CabinetModel.ScreenScale, -tip.Y / CabinetModel.ScreenScale);
        var radius = ArmPose.FingerRadius * PlayerMotion.Unit;
        Assert.InRange(point.DistanceTo(ContactTrajectoryCompiler.TouchCentre("A5")), 0, radius);
        Assert.Equal(radius, tip.Z, 2);
    }

    [Fact]
    public void LiftedHandCurlsTheOuterFingersNearTheOtherHandWithoutMovingTheContactFingers()
    {
        var chart = SimaiParser.ParseChart("(264){4}1$<5[8:1]/8$>4[8:1],1/8,,,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        var release = plan.Strokes.Last(s => s.Technique == HandTechnique.Slide).End;
        var pose = PlayerMotion.ForReplay(plan.Replay).At(release + .05);
        foreach (var (arm, side) in new[] { (pose.Left, -1), (pose.Right, 1) })
        {
            var open = HandRig.Solve(arm with { HandProximity = 0 }, side);
            var close = HandRig.Solve(arm with { HandProximity = 1 }, side);
            float Reach(HandRig hand, FingerChain finger) =>
                System.Numerics.Vector3.Dot(finger.Tip - hand.Palm, hand.Forward);
            Assert.True(Reach(close, close.Little) < Reach(open, open.Little));
            Assert.True(Reach(close, close.Ring) < Reach(open, open.Ring));
            Assert.Equal(Reach(open, open.Middle), Reach(close, close.Middle), 5);
            Assert.Equal(Reach(open, open.Index), Reach(close, close.Index), 5);
        }
    }

    [Fact]
    public void PairedPalmsKeepTheirFingersApartWhileLiftingOffTheLowerSectors()
    {
        var chart = SimaiParser.ParseChart("(264){4}1$<5[8:1]/8$>4[8:1],1/8,,,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var release = plan.Strokes.Last(s => s.Technique == HandTechnique.Slide).End;
        var motion = PlayerMotion.ForReplay(plan.Replay);
        foreach (var time in new[] { release, release + .05 })
        {
            var pose = motion.At(time);
            var left = HandRig.Solve(pose.Left, -1);
            var right = HandRig.Solve(pose.Right, 1);
            var radius = ArmPose.FingerRadius * PlayerMotion.Unit;
            foreach (var tip in new[] { left.Index.Tip, left.Middle.Tip, left.Thumb.Tip })
                Assert.True(tip.X < -radius);
            foreach (var tip in new[] { right.Index.Tip, right.Middle.Tip, right.Thumb.Tip })
                Assert.True(tip.X > radius);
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
    public void FrogGlovesFollowBothHandsAndReboundAfterAStop()
    {
        var pose = new PlayerMotion(new HandReplay([])).At(0);
        var arm = pose.Right;
        var motion = new PlayerMotion(new HandReplay([new(HandSide.Right, [
            new(0, new(-.5, 0), []), new(.5, new(-.5, 0), []),
            new(.65, new(.5, 0), []), new(1.5, new(.5, 0), [])])]));
        var mesh = new CharacterMesh();
        mesh.Build(pose);
        var bare = mesh.Vertices.ToArray();
        mesh.Gloves = true;
        mesh.Build(pose);
        Assert.True(mesh.Vertices.Count > bare.Length);
        Assert.All(mesh.Vertices, v => Assert.True(float.IsFinite(v.Normal.LengthSquared())));
        var still = mesh.Vertices.ToArray();
        mesh.Tongue.SetFrame(motion.At, .65);
        mesh.Build(pose);
        Assert.NotEqual(still, mesh.Vertices.ToArray());
        var moving = mesh.Vertices.ToArray();
        float Deflection(double time)
        {
            mesh.Tongue.SetFrame(motion.At, time);
            Span<System.Numerics.Vector3> bends = stackalloc System.Numerics.Vector3[TongueMotion.Segments + 1];
            mesh.Tongue.Bend(1, System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ, bends);
            Assert.Equal(default, bends[0]);
            return bends[^1].X;
        }
        Assert.True(Deflection(.63) < 0);
        Assert.True(Deflection(.74) > 0);
        Assert.Equal(0, Deflection(1.5), 4);
        mesh.Tongue.SetFrame(motion.At, .72);
        mesh.Build(pose);
        Assert.NotEqual(moving, mesh.Vertices.ToArray());
        mesh.Tongue.SetFrame(motion.At, .65);
        mesh.Build(pose);
        Assert.Equal(moving, mesh.Vertices.ToArray());
        mesh.Gloves = false;
        mesh.Build(pose);
        Assert.Equal(bare, mesh.Vertices.ToArray());
        if (!Frames.Export) return;
        using var stage = new StageRenderer();
        var palm = HandRig.Solve(arm, 1).Palm;
        var camera = new CameraSettings { HideCabinet = true, Distance = 2.5f, Pitch = .58f,
            Yaw = -.48f, X = palm.X, Y = palm.Y, Z = palm.Z };
        foreach (int frame in new[] { 0, 15, 18, 23, 30 })
        {
            mesh = new CharacterMesh { Gloves = true };
            mesh.Tongue.SetFrame(motion.At, .35 + frame / 60d);
            PlayerModel.DrawArm(mesh, arm, 1);
            var image = stage.Render(new Size(850, 850), ViewLayout.ThirdPerson, camera,
                pose, mesh, 0, new float[8], null, false);
            Frames.Save(image, $"cloth/{frame:00}.png");
        }
        mesh.Build(pose);
        Frames.Save(stage.Render(new Size(1000, 900), ViewLayout.FirstPerson, new CameraSettings { Portrait = false },
            pose, mesh, 0, new float[8], null, false), "gloves/first.png");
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
