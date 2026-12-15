using System.Numerics;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
public sealed class FineHandTests
{
    private static HandPlan Plan(string notes)
    {
        var chart = SimaiParser.ParseChart($"(120){notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Id} {e.Grade}")));
        return plan;
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void FreeThumbCurvesTowardIndexAndTucksWhenRelaxed(int side)
    {
        var pose = new PlayerMotion(new HandReplay([])).At(0);
        var arm = side < 0 ? pose.Left : pose.Right;
        var hand = HandRig.Solve(arm with { Relaxation = 0 }, side);
        var thumb = hand.Thumb;
        var inward = -hand.Across;
        var proximal = Vector3.Normalize(thumb.Second - thumb.First);
        var distal = Vector3.Normalize(thumb.Tip - thumb.Second);
        Assert.True(Vector3.Dot(thumb.First - thumb.Base, hand.Normal) <= 0);
        Assert.True(Vector3.Dot(distal, hand.Forward) > Vector3.Dot(proximal, hand.Forward));
        Assert.True(Vector3.Dot(distal, inward) < Vector3.Dot(proximal, inward));
        var relaxed = HandRig.Solve(arm with { Relaxation = 1 }, side).Thumb;
        Assert.True(Vector3.Dot(relaxed.Tip - thumb.Tip, inward) < 0);
        Assert.True(Vector3.Dot(relaxed.Tip - thumb.Tip, hand.Normal) < 0);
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
        var loaded = TestFiles.RoundTrip(new InputLog { Hands = plan.Tracks });
        Assert.Equal(plan.Replay.Events, loaded.Events);
        Assert.Equal(loaded.Events.OrderBy(e => e.Time), loaded.Events);
    }

    [Fact]
    public void OrdinaryJacksDoNotPinch()
    {
        var plan = Plan("{#0.0563}1,1,1,1,1,1");
        Assert.Equal(6, plan.Strokes.Count);
        Assert.All(plan.Replay.Events, e => Assert.Equal(InputChannel.Button, e.Channel));
    }

    [Theory]
    [InlineData("8b,7,6,5", "7b,6,5,4", "6b,5,4,3", 8, HandSide.Left)]
    [InlineData("1b,2,3,4", "2b,3,4,5", "3b,4,5,6", 1, HandSide.Right)]
    [InlineData("6b,5,4,3", "7b,6,5,4", "8b,7,6,5", 1, HandSide.Left)]
    [InlineData("4b,5,6,7", "3b,4,5,6", "2b,3,4,5", 8, HandSide.Right)]
    public void ThreeFastSideSweepsLeadIntoTwoInwardSweeps(string first, string next, string last, int key, HandSide hand)
    {
        var plan = Plan($"(177.6){{48}}{first},,,,,,{next},,,,,,{last},,,{{24}}{key},{key},{key},{key}");
        PlanAssert.Solved(plan);
        var sweeps = plan.Strokes.Where(s => s.NoteId < 12).ToArray();
        Assert.Equal(12, sweeps.Length);
        foreach (var stroke in sweeps)
        {
            Assert.Equal(hand, stroke.Hand);
            Assert.Equal(InputChannel.Touch, stroke.Channel);
            Assert.Equal(stroke.NoteId % 4 == 0 ? null : stroke.NoteId - 1, stroke.SweepFromNoteId);
        }
        var jack = plan.Strokes.Where(s => s.NoteId >= 12).ToArray();
        Assert.Equal(4, jack.Length);
        Assert.NotEqual(hand, jack[0].Hand);
        VerifyScoops(plan, jack);
    }

    [Fact]
    public void SustainedOverloadAllowsRepeatedInwardSweeps()
    {
        var plan = Plan("{#0.0563}" + string.Join(',', Enumerable.Repeat(2, 26)));
        Assert.Equal(26, plan.Strokes.Count);
        VerifyScoops(plan, plan.Strokes);
    }

    private static void VerifyScoops(HandPlan plan, IReadOnlyList<PlannedStroke> jack)
    {
        var replay = new HandReplay(plan.Tracks);
        for (var i = 0; i < jack.Count; i += 2)
        {
            var a = jack[i];
            var b = jack[i + 1];
            var key = plan.Chart.Notes[a.NoteId].StartPosition;
            Assert.Equal(a.Hand, b.Hand);
            if (i > 0) Assert.NotEqual(jack[i - 2].Hand, a.Hand);
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            Assert.Equal(a.End, b.Start);
            var outer = replay.PoseAt(a.Hand, a.Start)!;
            var inner = replay.PoseAt(b.Hand, b.Start)!;
            Assert.Equal(SlidePath.ButtonPosition(key, CabinetGeometry.ButtonRadius), outer.Position);
            Assert.True(inner.Position.DistanceTo(default) < 1);
            Assert.All(outer.Contacts, c => Assert.Equal(InputChannel.Button, c.Channel));
            Assert.All(inner.Contacts, c => Assert.Equal(InputChannel.Touch, c.Channel));
            Assert.Contains(replay.Events, e => e.IsDown && e.Area == $"A{key}" &&
                Math.Abs(e.Time - b.Start - 2d / 60) < 1e-8 && replay.HandForSource(e.Source) == a.Hand);
            Assert.Empty(replay.PoseAt(a.Hand, b.End)!.Contacts);
        }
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
                var scale = grip.Reverse ? 1 : CabinetModel.ScreenScale;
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
    [InlineData("{#0.30}B1,B2")]
    public void NeighbouringTouchesKeepTheirOwnBeats(string notes)
    {
        var plan = Plan(notes);
        Assert.Equal(plan.Chart.Notes.Count, plan.Strokes.Count);
        var motion = new PlayerMotion(plan.Replay);
        foreach (var stroke in plan.Strokes)
        {
            Assert.Equal(plan.Chart.Notes[stroke.NoteId].Time, stroke.Start, 7);
            var pose = plan.Replay.PoseAt(stroke.Hand, stroke.Start)!;
            Assert.All(pose.Contacts, c => Assert.Equal("fingers", c.RigidGroup));
            var player = motion.At(stroke.Start);
            var arm = stroke.Hand == HandSide.Left ? player.Left : player.Right;
            Assert.Equal(1f, arm.ScreenFingers);
            Assert.Equal(Vector3.Zero, arm.PalmAxis);
        }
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
    public void StaggeredClustersKeepTwoPalmStrikes()
    {
        var plan = Plan("{#0.23}B1/B2/E2,B4/B5/E5");
        Assert.Equal(2, plan.Strokes.Count);
        Assert.True(plan.Strokes[0].End < plan.Strokes[1].Start);
        foreach (var stroke in plan.Strokes)
        {
            Assert.Equal(plan.Chart.Notes[stroke.NoteId].Time, stroke.Start, 7);
            var pose = plan.Replay.PoseAt(stroke.Hand, stroke.Start)!;
            Assert.Contains(pose.Contacts, c => c.RigidGroup == "palm");
        }
    }

    [Fact]
    public void SimpleSlideUsesTwoPads()
    {
        var plan = Plan("1-5[4:1]");
        var s = Assert.Single(plan.Strokes, a => a.Technique == HandTechnique.Slide);
        var pose = plan.Replay.PoseAt(s.Hand, s.Start + .01)!;
        Assert.Equal(new[] { "index", "middle" }, pose.Contacts.Select(c => c.Id));
    }

    [Theory]
    [InlineData("1b,2,3,4,,,1b,2,3,4,,,1b,2,3,4", HandSide.Right)]
    [InlineData("8b,7,6,5,,,8b,7,6,5,,,8b,7,6,5", HandSide.Left)]
    [InlineData("1,2,3,4,,,2,3,4,5,,,3,4,5,6", HandSide.Right)]
    [InlineData("8,7,6,5,,,7,6,5,4,,,6,5,4,3", HandSide.Left)]
    public void RepeatedSideSweepsLiftAndReturnOnTheSameHand(string keys, HandSide hand)
    {
        var plan = Plan("{#0.037688442211}" + keys);
        PlanAssert.Solved(plan);
        var motion = new PlayerMotion(plan.Replay);
        var strokes = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(12, strokes.Length);
        for (var i = 0; i < strokes.Length; i++)
        {
            var stroke = strokes[i];
            Assert.Equal(hand, stroke.Hand);
            Assert.Equal(InputChannel.Touch, stroke.Channel);
            Assert.Equal(i % 4 == 0 ? (int?)null : i - 1, stroke.SweepFromNoteId);
            var pose = motion.At(stroke.Start);
            var arm = hand == HandSide.Right ? pose.Right : pose.Left;
            Assert.Equal(1f, arm.ScreenFingers);
            Assert.Equal(Vector3.Zero, arm.PalmAxis);
            if (i is 4 or 8)
                Assert.Empty(plan.Replay.PoseAt(hand, (strokes[i - 1].End + stroke.Start) / 2)!.Contacts);
        }
    }

    private static float Flexion(FingerChain chain)
    {
        var a = chain.First - chain.Base;
        var b = chain.Second - chain.First;
        return MathF.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b));
    }

    [Fact]
    public void QuickReboundKeepsTheFingersBracedUntilRest()
    {
        var point = SlidePath.ButtonPosition(1, CabinetGeometry.ButtonRadius);
        var fingers = ContactTrajectoryCompiler.Fingers(point, InputChannel.Button);
        var motion = new PlayerMotion(new HandReplay([new(HandSide.Right,
        [
            new(1, point, fingers), new(1.025, point, []),
            new(1.175, point, fingers), new(1.2, point, [])
        ])]));
        HandRig At(double t) => HandRig.Solve(motion.At(t).Right, 1);
        var down = At(1.01);
        var up = At(1.1);
        Assert.True(PanelSpace.Local(up.Wrist).Z > PanelSpace.Local(down.Wrist).Z);
        Assert.True(PanelSpace.Local(up.Forward).Z > PanelSpace.Local(down.Forward).Z);
        Assert.InRange(Math.Abs(Flexion(up.Index) - Flexion(down.Index)), 0, .002f);
        Assert.InRange(Math.Abs(Flexion(up.Little) - Flexion(down.Little)), 0, .002f);
        Assert.True(Flexion(At(1.8).Little) > Flexion(up.Little) + .2f);
    }

    [Theory]
    [InlineData("1-5[4:2]")]
    [InlineData("8-4[4:2]")]
    public void SlideTurnsTheWristWithoutChangingTheFingerShape(string pattern)
    {
        var plan = Plan(pattern);
        var slide = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        var motion = new PlayerMotion(plan.Replay);
        var side = slide.Hand == HandSide.Left ? -1 : 1;
        HandRig? first = null;
        var turn = 0f;
        for (var i = 0; i < 80; i++)
        {
            var time = slide.Start + (slide.End - slide.Start) * i / 80;
            var pose = motion.At(time);
            var hand = HandRig.Solve(side == 1 ? pose.Right : pose.Left, side);
            first ??= hand;
            turn = Math.Max(turn, Vector3.Distance(first.Value.Forward, hand.Forward));
            Assert.InRange(Math.Abs(Flexion(hand.Index) - Flexion(first.Value.Index)), 0, .005f);
            Assert.InRange(Math.Abs(Flexion(hand.Middle) - Flexion(first.Value.Middle)), 0, .005f);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(hand.Wrist, hand.Elbow), 4);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(hand.Elbow, hand.Shoulder), 4);
            var held = plan.Replay.PoseAt(slide.Hand, time)!;
            foreach (var contact in held.Contacts)
            {
                var p = new Vector3((float)(held.Position.X + contact.Offset.X) * CabinetModel.ScreenScale,
                    -(float)(held.Position.Y + contact.Offset.Y) * CabinetModel.ScreenScale, (float)contact.Radius);
                var tip = contact.Id == "index" ? hand.Index.Tip : hand.Middle.Tip;
                Assert.InRange(Vector3.Distance(PanelSpace.Local(tip), p), 0, .001f);
            }
        }
        Assert.True(turn > .1f);
    }

    [Theory]
    [InlineData("B2", "B3", "B4", "B5", "B6", "B7", HandSide.Left)]
    [InlineData("B7", "B6", "B5", "B4", "B3", "B2", HandSide.Right)]
    public void CenterIsHandedOffBeforeTheStartingHandSpreads(string a, string b, string c, string d,
        string e, string f, HandSide first)
    {
        var plan = Plan($"{{4}}Ch[4:6]/{a}h[4:6],{b}h[4:5],{c}h[4:4],{d}h[4:3],{e}h[4:2],{f}h[4:1]");
        var center = plan.Replay.Events.Where(ev => ev.Area == "C").ToArray();
        Assert.Equal(new[] { true, true, false, false }, center.Select(ev => ev.IsDown));
        Assert.Equal(first, plan.Replay.HandForSource(center[0].Source));
        Assert.NotEqual(first, plan.Replay.HandForSource(center[1].Source));
        Assert.True(center[1].Time < center[2].Time);
        Assert.Equal(center[0].Source, center[2].Source);
        Assert.Equal(center[1].Source, center[3].Source);
        Assert.Equal(2, plan.Strokes.Count(s => s.Method == "hold-relay"));
        Assert.All(plan.Results, r => Assert.Equal(AchievementGrade.Perfect, r.Grade));

        var motion = new PlayerMotion(plan.Replay);
        var side = first == HandSide.Left ? -1 : 1;
        HandRig StartingHand(double time)
        {
            var pose = motion.At(time);
            return HandRig.Solve(first == HandSide.Left ? pose.Left : pose.Right, side);
        }

        var start = StartingHand(center[0].Time + .01);
        var spread = StartingHand(center[2].Time - .04);
        Assert.True(Vector3.Distance(start.Wrist, spread.Wrist) > .1f);
        Assert.InRange(Vector3.Distance(start.Middle.Tip, spread.Middle.Tip), 0, .001f);
    }

    [Theory]
    [InlineData("4,5,3,2,4,5,3,2,5,6,2,1,5,6,2,1,8", -1)]
    [InlineData("5,4,6,7,5,4,6,7,4,3,7,8,4,3,7,8,1", 1)]
    public void ClimbingPalmPointsUpTheNextLane(string notes, int side)
    {
        var plan = Plan("{#0.04223}" + notes);
        var motion = new PlayerMotion(plan.Replay);
        var palms = plan.Strokes.Where(s => s.Method == "palm-pair" && s.Hand == plan.Strokes[0].Hand).ToArray();
        Assert.Equal(4, palms.Length);
        foreach (var stroke in palms)
        {
            var pose = motion.At(stroke.Start + .008);
            var rig = HandRig.Solve(side < 0 ? pose.Left : pose.Right, side);
            var direction = PanelSpace.Local(rig.Forward);
            Assert.True(direction.X * side > .4 && direction.Y > .4, direction.ToString());
        }
    }

    [Theory]
    [InlineData("3,4,7,6,3,4,7,6,1,2,7,6,1,2,7,6,C")]
    [InlineData("4,5,3,2,4,5,3,2,5,6,2,1,5,6,2,1,8")]
    public void FlatHandReachesBothASensorsAtOnce(string notes)
    {
        var plan = Plan("{#0.041666666667}" + notes);
        var motion = new PlayerMotion(plan.Replay);
        var palms = plan.Strokes.Where(s => s.Method == "palm-pair").ToArray();
        Assert.Equal(8, palms.Length);
        foreach (var stroke in palms)
        {
            var pose = motion.At(stroke.End - .012);
            var side = stroke.Hand == HandSide.Left ? -1 : 1;
            var rig = HandRig.Solve(side < 0 ? pose.Left : pose.Right, side);
            var fan = Vector3.Dot(rig.Little.Tip - rig.Index.Tip - (rig.Little.Base - rig.Index.Base), rig.Across);
            Assert.True(fan > .015f, $"finger spread: {fan}");
            var alignment = Vector3.Dot(Vector3.Normalize(rig.Palm - rig.Wrist), Vector3.Normalize(rig.Wrist - rig.Elbow));
            Assert.True(alignment >= MathF.Cos(MathF.PI / 4) - 1e-5f);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(rig.Elbow, rig.Wrist), 4);
            Assert.Equal(PlayerMotion.ArmSegment, Vector3.Distance(rig.Elbow, rig.Shoulder), 4);
            var mesh = new CharacterMesh();
            if (stroke.Hand == HandSide.Left) PlayerModel.DrawArm(mesh, pose.Left, -1);
            else PlayerModel.DrawArm(mesh, pose.Right, 1);
            var areas = mesh.Vertices.Select(v => PanelSpace.Local(v.Position))
                .Where(p => Math.Abs(p.Z) < .025f)
                .SelectMany(p => ContactMapper.AreasAt(InputChannel.Touch,
                    new(p.X / CabinetModel.ScreenScale, -p.Y / CabinetModel.ScreenScale), 0)).ToHashSet();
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
                var centre = new Vector3((float)(held.Position.X + c.Offset.X) * CabinetModel.ScreenScale,
                    (float)(-held.Position.Y - c.Offset.Y) * CabinetModel.ScreenScale, 0);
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
