using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class FineHandTests
{
    private static HandPlan Plan(string notes)
    {
        var chart = SimaiParser.ParseChart($"(120){notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Id} {e.Grade}")));
        return plan;
    }

    [Fact]
    public void JackUsesEightAlternatingPinchesAndOneTail()
    {
        var plan = Plan("{#0.04222972973}" + string.Join(',', Enumerable.Repeat(1, 17)));
        var pinches = plan.Strokes.Where(s => s.Method == "jack-pinch").ToArray();
        Assert.Equal(8, pinches.Length);
        Assert.Equal(9, plan.Strokes.Count);
        var motion = new PlayerMotion(plan.Replay);
        foreach (var s in pinches)
        {
            var pose = plan.Replay.PoseAt(s.Hand, s.Start)!;
            Assert.Equal(4, pose.Contacts.Count(c => c.Channel == InputChannel.Button));
            var thumb = Assert.Single(pose.Contacts, c => c.Channel == InputChannel.Touch);
            var arm = s.Hand == HandSide.Left ? motion.At(s.Start).Left : motion.At(s.Start).Right;
            Assert.Equal(1, arm.Targets.Grip.Weight);
            Assert.Equal(default, arm.Targets.Thumb);
            var hit = Assert.Single(plan.Replay.Events, e => e.Area == "A1" && e.IsDown && e.Time >= s.Start && e.Time < s.Start + .05);
            Assert.Equal(2d / 60, hit.Time - s.Start, 8);
            Assert.Equal(s.Hand, plan.Replay.HandForSource(hit.Source));
            Assert.Contains(plan.Replay.Events, e => !e.IsDown && e.Source == hit.Source && Math.Abs(e.Time - s.End - thumb.DelaySeconds) < 1e-8);
        }
        Assert.All(pinches.Zip(pinches.Skip(1)), p => Assert.NotEqual(p.First.Hand, p.Second.Hand));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ConsecutivePinchesLiftAsOneHand(int key)
    {
        var plan = Plan("{#0.04223}" + string.Join(',', Enumerable.Repeat(key, 12)));
        var motion = new PlayerMotion(plan.Replay);
        foreach (var hand in new[] { HandSide.Left, HandSide.Right })
        {
            var run = plan.Strokes.Where(s => s.Hand == hand && s.Method == "jack-pinch").ToArray();
            Assert.True(run.Length >= 2);
            Vector3[] Pads(double time)
            {
                var arm = hand == HandSide.Left ? motion.At(time).Left : motion.At(time).Right;
                Assert.Equal(1, arm.Targets.Grip.Weight);
                var mesh = new CharacterMesh();
                PlayerModel.DrawArm(mesh, arm, hand == HandSide.Left ? -1 : 1);
                // 各指最末截面都收束到一个点，各取一次。
                return mesh.Vertices.Where(v => v.UV.X == 0).GroupBy(v => v.Position)
                    .Where(g => g.Count() == 16).Select(g => PanelSpace.Local(g.Key)).ToArray();
            }
            var down = Pads(run[0].Start);
            Assert.Equal(5, down.Length);
            var apex = (run[0].End + run[1].Start) / 2;
            Assert.True(Pads(apex)[^1].Z > down[^1].Z + .05f);
            foreach (var t in new[] { run[0].Start + .012, run[0].End, apex, run[1].Start - .012, run[1].Start })
            {
                var pads = Pads(t);
                Assert.Equal(5, pads.Length);
                for (var i = 0; i < 4; i++)
                    Assert.InRange(Vector3.Distance(pads[i] - pads[^1], down[i] - down[^1]), 0, .002f);
            }
        }
    }

    [Fact]
    public void FastStreamPinchesShortRepeatsWithoutMergingOtherKeys()
    {
        var plan = Plan("{#0.04222972973}3,3,5,4,8,8,6,7,1,1,3,2,7,7,5,6");
        var pinches = plan.Strokes.Where(s => s.Method == "jack-pinch").ToArray();
        Assert.Equal(new[] { 0, 4, 8, 12 }, pinches.Select(s => s.NoteId));
    }

    [Fact]
    public void DelayedEdgesSurviveReloadAndKeepTheirOrder()
    {
        var plan = Plan("{#0.04223}1,1,1,1");
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(new InputLog { Hands = plan.Tracks },
                new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }));
            var loaded = InputLog.Load(file);
            Assert.Equal(plan.Replay.Events, loaded.Events);
            Assert.True(loaded.Events.Select(e => e.Time).SequenceEqual(loaded.Events.Select(e => e.Time).Order()));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void OrdinaryJacksDoNotPinch()
    {
        var plan = Plan("{#0.0563}1,1,1,1,1,1");
        Assert.Equal(6, plan.Strokes.Count);
        Assert.All(plan.Replay.Events, e => Assert.Equal(InputChannel.Button, e.Channel));
    }

    [Fact]
    public void DoubleStairsReverseTheGripAtTheBottom()
    {
        var plan = Plan("{#0.041666666667}2,3,2,3,2/4,3/5,4/6,5/7,6");
        var pinches = plan.Strokes.Where(s => s.Method == "stair-pinch").ToArray();
        Assert.Equal(4, pinches.Length);
        Assert.All(pinches.GroupBy(s => s.Start), row => Assert.Equal(2, row.Select(s => s.Hand).Distinct().Count()));
        Assert.Equal(3, plan.Replay.Events.Count(e => e.IsDown && e.Source.EndsWith("outer-thumb")));
        Assert.Equal(1, plan.Replay.Events.Count(e => e.IsDown && e.Source.EndsWith("pinch-thumb") && e.Area.StartsWith('A')));
        var motion = new PlayerMotion(plan.Replay);
        var mesh = new CharacterMesh();
        foreach (var time in pinches.Select(s => s.Start).Distinct())
        {
            var pose = motion.At(time);
            mesh.Build(pose);
            Assert.DoesNotContain(mesh.Vertices, v => !float.IsFinite(v.Normal.LengthSquared()));
            foreach (var arm in new[] { pose.Left, pose.Right })
            {
                var grip = arm.Targets.Grip;
                var point = grip.Reverse ? grip.Key : grip.Glass;
                var scale = grip.Reverse ? 1 : ReplayScene.ScreenScale;
                var centre = PanelSpace.World(new((float)point.X * scale, -(float)point.Y * scale, .04f));
                // 拇指随整手落在目标处，且不参与第一人称的前臂缩窄。
                Assert.Contains(mesh.Vertices, v => (v.Position - centre).Length() < .045f && v.UV.X == 0);
            }
        }
    }

    [Theory]
    [InlineData("B1/B2/E2")]
    [InlineData("B1/B2/B3/B4/B5")]
    public void OnePalmCanTriggerTheGroup(string chord)
    {
        var plan = Plan(chord);
        var strike = Assert.Single(plan.Strokes);
        Assert.All(plan.Replay.PoseAt(strike.Hand, strike.Start)!.Contacts, c => Assert.Equal("palm", c.RigidGroup));
        Assert.Contains(plan.Results, e => e.Reason == "touch-group");
        Assert.Equal(plan.Chart.Notes.Count - 1, plan.Diagnostics!.CoveredDemands.Count);
    }

    [Theory]
    [InlineData("{#0.116}B1,B2,E2")]
    [InlineData("{#0.280}A1,A2")]
    public void NeighbouringTouchesShareOneStrikeAcrossBeats(string notes)
    {
        var plan = Plan(notes);
        var strike = Assert.Single(plan.Strokes);
        Assert.Equal("cluster-touch", strike.Method);
        Assert.All(plan.Chart.Notes, n => Assert.InRange(Math.Abs(n.Time - strike.Start), 0, .150));
        Assert.All(plan.Results, r => Assert.NotEqual("touch-group", r.Reason));
    }

    [Theory]
    [InlineData("{#0.31}A1,A2")]
    [InlineData("{#0.12}A1,A1")]
    [InlineData("{#0.12}A1,A5")]
    public void SeparateContactsStillRequireTwoStrikes(string notes)
    {
        Assert.Equal(2, Plan(notes).Strokes.Count);
    }

    [Fact]
    public void TouchWindowBoundaryRequiresASharedLogicTick()
    {
        const string simai = "(120){#0.30}B1,B2,E";
        var aligned = HumanPlanner.Plan(SimaiParser.ParseChart(simai, first: 1));
        Assert.True(aligned.AllCriticalPerfect);
        Assert.Equal(1.15, Assert.Single(aligned.Strokes).Start, 8);
        Assert.Equal(2, HumanPlanner.Plan(SimaiParser.ParseChart(simai, first: 1.001)).Strokes.Count);
    }

    [Fact]
    public void SimpleSlideUsesTwoPads()
    {
        var plan = Plan("1-5[4:1]");
        var s = Assert.Single(plan.Strokes, a => a.Technique == HandTechnique.Slide);
        var pose = plan.Replay.PoseAt(s.Hand, s.Start + .01)!;
        Assert.Equal(new[] { "index", "middle" }, pose.Contacts.Select(c => c.Id));
    }

    [Fact]
    public void FlatHandReachesBothASensorsAtOnce()
    {
        var plan = Plan("{#0.041666666667}3,4,7,6,3,4,7,6,1,2,7,6,1,2,7,6,C");
        var motion = new PlayerMotion(plan.Replay);
        var palms = plan.Strokes.Where(s => s.Method == "palm-pair").ToArray();
        Assert.Equal(8, palms.Length);
        foreach (var stroke in palms)
        {
            var pose = motion.At(stroke.End - .012);
            var mesh = new CharacterMesh();
            if (stroke.Hand == HandSide.Left) PlayerModel.DrawArm(mesh, pose.Left, -1);
            else PlayerModel.DrawArm(mesh, pose.Right, 1);
            var areas = mesh.Vertices.Select(v => PanelSpace.Local(v.Position))
                .Where(p => Math.Abs(p.Z) < .025f)
                .SelectMany(p => ContactMapper.AreasAt(InputChannel.Touch,
                    new(p.X / ReplayScene.ScreenScale, -p.Y / ReplayScene.ScreenScale), 0)).ToHashSet();
            foreach (var note in plan.Chart.Notes.Skip(stroke.NoteId).Take(2))
                Assert.Contains($"A{note.StartPosition}", areas);
        }
    }

    [Fact]
    public void InnerHoldsKeepEachPadOnGlass()
    {
        var plan = Plan("{4}Ch[4:6]/B2h[4:6],B3h[4:5],B4h[4:4],B5h[4:3],B6h[4:2],B7h[4:1]");
        var time = plan.Chart.Notes[^1].Time + .05;
        var pose = new PlayerMotion(plan.Replay).At(time);
        var count = 0;
        foreach (var side in new[] { HandSide.Left, HandSide.Right })
        {
            var mesh = new CharacterMesh();
            if (side == HandSide.Left) PlayerModel.DrawArm(mesh, pose.Left, -1);
            else PlayerModel.DrawArm(mesh, pose.Right, 1);
            var held = plan.Replay.PoseAt(side, time)!;
            foreach (var c in held.Contacts)
            {
                var centre = new Vector3((float)(held.Position.X + c.Offset.X) * ReplayScene.ScreenScale,
                    (float)(-held.Position.Y - c.Offset.Y) * ReplayScene.ScreenScale, 0);
                var distance = mesh.Vertices.Min(v => Vector3.Distance(PanelSpace.Local(v.Position), centre));
                Assert.True(distance < .035f, $"{side} {c.Id}: {distance}");
                count++;
            }
        }
        Assert.Equal(7, count);
    }

    [Theory]
    [InlineData(.22f, 0f, -.10f)]
    [InlineData(2f, 3f, 0f)]
    [InlineData(-1f, -1f, 1f)]
    public void FingerBonesKeepLengthAndJointLimits(float x, float y, float z)
    {
        var chain = FingerChain.Solve(default, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            new(x, y, z), .30f, -.14f, .14f);
        var a = chain.First - chain.Base;
        var b = chain.Second - chain.First;
        var c = chain.Tip - chain.Second;
        Assert.Equal(.144f, a.Length(), 5);
        Assert.Equal(.090f, b.Length(), 5);
        Assert.Equal(.066f, c.Length(), 5);
        Assert.InRange(MathF.Atan2(a.Y, a.X), -.141f, .141f);
        static float Angle(Vector3 u, Vector3 v) => MathF.Atan2(Vector3.Cross(u, v).Length(), Vector3.Dot(u, v));
        Assert.InRange(Angle(a, b), 0, 1.70f);
        Assert.Equal(Angle(a, b) * 2 / 3, Angle(b, c), 5);
    }

    [Fact]
    public void AddingAFingerLiftsThePalmButKeepsTheFirstContact()
    {
        var first = new HandContact("finger1", InputChannel.Touch, new(-.1, 0), .035) { RigidGroup = "spread" };
        var second = first with { Id = "finger2", Offset = new(.1, 0) };
        var replay = new HandReplay([new(HandSide.Right, [new(1, default, [first]), new(1.5, default, [first, second]),
            new(2, default, [])])]);
        var motion = new PlayerMotion(replay);
        var lifted = motion.At(1.405).Right;
        var down = motion.At(1.5).Right;
        Assert.True(PanelSpace.Local(lifted.Palm).Z > PanelSpace.Local(down.Palm).Z);
        Assert.Equal(lifted.Targets.Index, down.Targets.Index);
        Assert.Equal(0, lifted.Targets.Middle.W, 5);
        Assert.Equal(1, down.Targets.Middle.W);
    }
}
