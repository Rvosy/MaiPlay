using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class LockedSweepTests
{
    [Theory]
    [InlineData(238, false)]
    [InlineData(230, true)]
    public void FreeHandSweepsThenLiftsOverTheHeldKeyAndTakesTheNextHold(int bpm, bool mirror)
    {
        int Key(int n) => mirror ? 9 - n : n;
        var rows = new string[49];
        rows[0] = $"{Key(4)}h[4:1]/{Key(5)}h[4:3]";
        for (var i = 0; i < 3; i++)
        {
            int[] keys = [3, 2, 1, 8, 7, 6];
            if (i == 1) Array.Reverse(keys);
            for (var j = 0; j < keys.Length; j++) rows[i * 16 + 9 + j] = $"{Key(keys[j])}x";
        }
        rows[16] = $"{Key(4)}xh[4:3]";
        rows[32] = $"{Key(5)}xh[4:2]";
        rows[48] = $"{Key(4)}x";
        var plan = Solve($"({bpm}){{32}}{string.Join(',', rows)},E");
        for (var i = 0; i < 3; i++)
        {
            var notes = plan.Chart.Notes.Skip(2 + i * 7).Take(7).ToArray();
            var strokes = notes.Select(n => Assert.Single(plan.Strokes, s => s.NoteId == n.Id)).ToArray();
            var hand = notes[^1].StartPosition > 4 ? HandSide.Left : HandSide.Right;
            Assert.All(strokes, s => Assert.Equal(hand, s.Hand));
            AssertSweep(plan, strokes[..^1]);
            Assert.Null(strokes[^1].SweepFromNoteId);
            Assert.Empty(plan.Replay.PoseAt(hand, (strokes[^2].End + strokes[^1].Start) / 2)!.Contacts);
            var other = hand == HandSide.Left ? HandSide.Right : HandSide.Left;
            Assert.NotEmpty(plan.Replay.PoseAt(other, strokes[3].Start)!.Contacts);
        }
    }

    [Theory]
    [InlineData(238, false)]
    [InlineData(230, true)]
    public void RotationEndsOnTheNearHandAndTheOtherPalmSweepsBothInnerRings(int bpm, bool mirror)
    {
        int Key(int n) => mirror ? 9 - n : n;
        var run = Enumerable.Range(1, 15).Select(n => Key(n % 8 + 1));
        var b = Enumerable.Range(1, 8).Select(n => $"B{Key(n)}");
        var e = Enumerable.Range(1, 8).Select(n => $"E{(mirror ? (9 - n) % 8 + 1 : n)}");
        var plan = Solve($"({bpm}){{32}}{Key(1)}x/{Key(5)}x,{string.Join(',', run)}," +
            $"{{2}}{Key(1)}xh[1:1]/{Key(5)}x,{{32}}{string.Join(',', b.Concat(e))},E");
        var hold = Assert.Single(plan.Chart.Notes, n => n.Kind == NoteKind.Hold);
        var anchor = Assert.Single(plan.Strokes, s => s.NoteId == hold.Id);
        Assert.Equal(mirror ? HandSide.Left : HandSide.Right, anchor.Hand);
        var entry = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].Time > plan.Chart.Notes[0].Time &&
            plan.Chart.Notes[s.NoteId].Time < hold.Time).Append(anchor).ToArray();
        Assert.All(entry, s => Assert.Equal(anchor.Hand, s.Hand));
        AssertSweep(plan, entry);
        var touches = plan.Strokes.Where(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Touch).ToArray();
        Assert.Equal(16, touches.Length);
        AssertSweep(plan, touches);
        foreach (var stroke in touches)
        {
            Assert.NotEqual(anchor.Hand, stroke.Hand);
            Assert.NotEmpty(plan.Replay.PoseAt(anchor.Hand, stroke.Start)!.Contacts);
            Assert.True(plan.Replay.PoseAt(stroke.Hand, stroke.Start)!.Position.DistanceTo(default) <
                SlidePath.TouchPosition("E1").DistanceTo(default));
        }
    }

    private static HandPlan Solve(string source)
    {
        var chart = SimaiParser.ParseChart(source, first: 1.003);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 12, VerificationCandidates = 1 });
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        return plan;
    }

    private static void AssertSweep(HandPlan plan, PlannedStroke[] strokes)
    {
        foreach (var (a, b) in strokes.Zip(strokes.Skip(1)))
        {
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            var pose = plan.Replay.PoseAt(a.Hand, (a.Start + b.Start) / 2)!;
            Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Touch);
        }
    }
}
