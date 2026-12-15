using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MaiPlay.Core;
using MaiPlay.Rendering;
using MaiPlay.Skins;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class GloveAdjustmentTests
{
    private static readonly HandContact[] Touch = [new("tip", InputChannel.Touch, default, .035)];

    [Theory]
    [InlineData(.99, 0)]
    [InlineData(1, 2)]
    [InlineData(1.49, 2)]
    [InlineData(1.5, 4)]
    [InlineData(6, 4)]
    public void BothHandsMustBeFreeAndReadyBeforeNextContact(double gap, int count)
    {
        var replay = new HandReplay([
            new(HandSide.Left, [new(0, default, Touch), new(.5, default, [])]),
            new(HandSide.Right, [new(.25, default, Touch), new(2, default, []),
                new(2 + gap, default, Touch), new(2.1 + gap, default, [])])]);
        var adjustments = new GloveAdjustments(SimaiParser.ParseChart("(120){4}1,2,E"), replay);
        int left = 0, right = 0;
        var previous = 0f;
        for (int i = -100; i <= (3 + gap) * 240; i++)
        {
            var t = i / 240d;
            var tug = adjustments.At(t);
            if (t <= 2 || t >= 2 + gap - .08) Assert.Equal(default, tug);
            if (tug.Pull > .95 && previous <= .95)
            {
                if (tug.RightRaised == 0)
                {
                    Assert.Equal(left, tug.LeftTurn);
                    left++;
                }
                else
                {
                    Assert.Equal(right, tug.RightTurn);
                    right++;
                }
            }
            previous = tug.Pull;
        }
        Assert.Equal(Math.Min(2, count), left);
        Assert.Equal(Math.Max(0, count - 2), right);
    }

    [Fact]
    public void EachGloveNeedsItsOwn96NotesEvenAcrossLongBreaks()
    {
        // 第一次只够提左手。第二次有充足时间，但只有右手可以提。
        var chords = string.Concat(Enumerable.Repeat("1/5,", 47));
        var chart = SimaiParser.ParseChart($"(120){{#1.25}}1,{{#8.75}}2,{{#0.1}}{chords}{{#2}}3,4,{{#10}}5,6,E");
        var replay = new HandReplay([new(HandSide.Left, [
            new(0, default, Touch), new(.25, default, []),
            new(1.25, default, Touch), new(1.5, default, []),
            new(10, default, Touch), new(14.65, default, []),
            new(14.7, default, Touch), new(14.8, default, []),
            new(16.7, default, Touch), new(16.8, default, []),
            new(18.7, default, Touch), new(18.8, default, []),
            new(28.7, default, Touch), new(28.8, default, [])])]);
        var adjustments = new GloveAdjustments(chart, replay);
        void AssertSingle(double release, double nextContact, bool right)
        {
            var pulls = Enumerable.Range(0, (int)((nextContact - release) * 240)).Select(i => adjustments.At(release + i / 240d))
                .Where(t => t.Pull > .9f).ToArray();
            Assert.NotEmpty(pulls);
            Assert.All(pulls, t => Assert.Equal(right ? 1f : 0f, t.RightRaised));
            Assert.Contains(pulls, t => (right ? t.RightTurn : t.LeftTurn) == 1);
        }
        AssertSingle(.25, 1.25, false);
        AssertSingle(1.5, 10, true);
        AssertSingle(14.8, 16.7, false); // 左手经过 96 个音符，右手只经过 95 个。
        AssertSingle(16.8, 18.7, true);
        Assert.Equal(default, adjustments.At(19.3));
        AssertSingle(1.5, 10, true);
    }

    [Fact]
    public void AdjustingBothSkipsBreakAfter95NotesAndRearmsBothOnThe96th()
    {
        var taps = string.Concat(Enumerable.Repeat("1,", 94));
        var chart = SimaiParser.ParseChart($"(120){{#2}}1,{{#0.1}}{taps}{{#3}}2,3,4,E");
        var replay = new HandReplay([new(HandSide.Left, [
            new(0, default, Touch), new(.5, default, []),
            new(2, default, Touch), new(11.5, default, []),
            new(14.4, default, Touch), new(14.5, default, []),
            new(17.4, default, Touch), new(17.5, default, [])])]);
        var adjustments = new GloveAdjustments(chart, replay);
        Assert.Equal(default, adjustments.At(12));
        Assert.True(adjustments.At(15) is { Weight: 1, RightRaised: 1 });
        Assert.True(adjustments.At(15.9) is { Weight: 1, RightRaised: 0 });
    }

    [Fact]
    public void SpareTimeSlowsEachSequenceWithoutStretchingAcrossTheWholeBreak()
    {
        var chart = SimaiParser.ParseChart("(120){4}1,2,E");
        double FirstPull(double gap)
        {
            var replay = new HandReplay([new(HandSide.Left, [
                new(0, default, Touch), new(.25, default, []),
                new(.25 + gap, default, Touch), new(.35 + gap, default, [])])]);
            var adjustments = new GloveAdjustments(chart, replay);
            return Enumerable.Range(0, 500).Select(i => i / 1000d)
                .First(t => adjustments.At(.25 + .04 + t).Pull > .999f);
        }
        Assert.Equal(.248, FirstPull(1), 3);
        Assert.Equal(.248, FirstPull(1.5), 3);
        Assert.InRange(FirstPull(1.4), .25, .37);
        Assert.True(FirstPull(1.5) < FirstPull(2));
        Assert.True(FirstPull(2) < FirstPull(4));
        Assert.InRange(FirstPull(30), .36, .372);
    }

    [Fact]
    public void QuickTugsFollowTheInnerCuffAndClearTheOtherHandWhenSwapping()
    {
        var chart = SimaiParser.ParseChart("(120){#1.6}7/2,6/3,8/1,E", first: 1);
        var replay = HumanPlanner.Plan(chart).Replay;
        var adjustments = new GloveAdjustments(chart, replay);
        var motion = PlayerMotion.ForReplay(replay);
        var camera = new CameraSettings { EyeDistance = 1.8f, Portrait = false };
        var pulled = new HashSet<int>();
        int swaps = 0;
        for (int i = 240; i < 4.2 * 240; i++)
        {
            var time = i / 240d;
            var tug = adjustments.At(time);
            if (tug.Weight == 0) continue;
            var pose = motion.At(time);
            var left = tug.Apply(HandRig.Solve(pose.Left, -1), -1);
            var right = tug.Apply(HandRig.Solve(pose.Right, 1), 1);
            foreach (var rig in new[] { left, right })
            {
                Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(rig.Elbow, rig.Wrist), 4);
                Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(rig.Elbow, rig.Shoulder), 4);
                Assert.Equal(.294f, Vector3.Distance(rig.Index.Base, rig.Index.First) +
                    Vector3.Distance(rig.Index.First, rig.Index.Second) + Vector3.Distance(rig.Index.Second, rig.Index.Tip), 4);
            }
            if (tug.RightRaised is > .3f and < .7f)
            {
                swaps++;
                Assert.True(left.Middle.Tip.X < right.Middle.Tip.X - .07f);
                Assert.True(left.Index.Tip.X < right.Index.Tip.X - .07f);
            }
            if (tug.Pull < .9f) continue;
            var side = tug.RightRaised > .5f ? 1 : -1;
            var (up, grab) = side == 1 ? (right, left) : (left, right);
            pulled.Add(side);
            var back = (side > 0 ? tug.RightTurn : tug.LeftTurn) > .5f;
            Assert.True(back ? up.Normal.Z > .55f : up.Normal.Z < -.55f);
            Assert.True(up.Forward.Y > .8f);
            // 拉到最近机位时，整只手和抓点也应留在横屏视野内。
            var projection = camera.Projection(true, 1.68f, pose, false, .17f);
            foreach (var point in new[] { up.Middle.Tip, up.Wrist, grab.Wrist, grab.Index.Tip, grab.Thumb.Tip })
            {
                var clip = Vector4.Transform(new Vector4(point, 1), projection);
                Assert.InRange(clip.Y / clip.W, -.95f, .95f);
                Assert.InRange(clip.X / clip.W, -.95f, .95f);
            }
            var pinch = (grab.Thumb.Tip + grab.Index.Tip) / 2;
            Assert.InRange(Vector3.Distance(grab.Thumb.Tip, grab.Index.Tip), .065f, .10f);
            Assert.InRange(Vector3.Distance(pinch, up.Wrist + tug.CuffShift(side)), .1f, .18f);
            Assert.True(Vector3.Dot(pinch - up.Wrist, up.Normal) * (back ? 1 : -1) > .05f);
        }
        Assert.Equal(2, pulled.Count);
        Assert.True(swaps > 0);
    }

    [AvaloniaFact]
    public void EarlySlideReleaseAllowsTugsAndSeekingRestoresTheSameFrame()
    {
        var chart = SimaiParser.ParseChart("(120){#2.1}1-5[0.5##3],2,E", first: 1);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var key = SlidePath.ButtonPosition(2, CabinetGeometry.ButtonRadius);
        var replay = new HandReplay([
            new(HandSide.Left, [new(1.1, SlidePath.TouchPosition("A1"), Touch),
                new(1.55, SlidePath.TouchPosition("A5"), Touch), new(1.6, SlidePath.TouchPosition("A5"), [])]),
            new(HandSide.Right, [new(3.1, key, ContactTrajectoryCompiler.Fingers(key, InputChannel.Button)), new(3.15, key, [])])]);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        using var skin = SkinLibrary.Load(AppSettings.DefaultSkinPath);
        var view = new GameView { Chart = chart, HandReplay = replay, Session = session, Skin = skin,
            Layout = ViewLayout.FirstPerson, Camera = new() { Portrait = false }, OpeningSeconds = 0 };
        view.PrepareReplay(replay.Events);
        var host = new Window { Content = view, Width = 960, Height = 600 };
        host.Show();
        try
        {
            byte[] Frame(double time, string name)
            {
                session.Seek(time);
                view.Time = time;
                return PlayfieldFrames.DrawView(view, $"gloves/{name}.png", 960, 600);
            }
            var first = Frame(1.902, "left");
            Assert.True(session.GetResult(slide)?.Time < view.Time && view.Time < slide.EndTime);
            view.Camera.AdjustGloves = false;
            Assert.False(first.SequenceEqual(Frame(1.902, "off")));
            view.Camera.AdjustGloves = true;
            Frame(2.158, "back");
            Frame(2.448, "right");
            Frames.AssertSameScene(first, Frame(1.902, "seek"));
            view.Camera.Gloves = false;
            var bare = Frame(1.902, "bare");
            view.Camera.AdjustGloves = false;
            Frames.AssertSameScene(bare, Frame(1.902, "bare-off"));
            view.Camera.Gloves = true;
            view.Layout = ViewLayout.Flat;
            var flat = Frame(1.902, "flat");
            view.Camera.AdjustGloves = true;
            Assert.Equal(flat, Frame(1.902, "flat-on"));
            if (Frames.Export)
            {
                view.Layout = ViewLayout.ThirdPerson;
                Frame(1.902, "side");
                view.Camera.Reset(-1.57f, .04f, 12);
                view.Camera.Y = -.68f;
                Frame(1.902, "profile");
                var demo = SimaiParser.ParseChart("(160){8}7,2,8,1,{#1.55}7/2,{#1.1}6/3,{8}8/1,2,7,3,E", first: 1);
                var plan = HumanPlanner.Plan(demo);
                view.Layout = ViewLayout.FirstPerson;
                view.Chart = demo;
                view.Session = session = new PlaybackSession(demo, PlayMode.Algorithm, plan.Replay.Events);
                view.HandReplay = plan.Replay;
                view.PrepareReplay(plan.Replay.Events);
                for (int i = 0; i < 270; i++) Frame(.8 + i / 60d, $"frame-{i:000}");
            }
        }
        finally { host.Close(); }
    }
}
