using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

public sealed class HoldPostureTests
{
    [Theory]
    [InlineData("2,4,2,4h[16:9],,,,,5h[16:8],,,,,,,,6,5,6,5h[16:9]", HandSide.Right)]
    [InlineData("7,5,7,5h[16:9],,,,,4h[16:8],,,,,,,,3,4,3,4h[16:9]", HandSide.Left)]
    public void OverlappingHoldsAfterAlternationCanReturnToTheirOwnSides(string notes, HandSide first)
    {
        var chart = SimaiParser.ParseChart($"(190){{16}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var holds = plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Hold).ToArray();
        Assert.Equal(first, holds[0].Hand);
        Assert.NotEqual(first, holds[1].Hand);
        Assert.True(holds[0].End > holds[1].Start);
        var motion = new PlayerMotion(plan.Replay);
        for (var t = holds[1].Start; t < holds[0].End; t += PlaybackSession.LogicStep)
        {
            Assert.False(PlayerMotion.Overlap(motion.At(t)));
            Assert.NotEmpty(plan.Replay.PoseAt(HandSide.Left, t)!.Contacts);
            Assert.NotEmpty(plan.Replay.PoseAt(HandSide.Right, t)!.Contacts);
        }
    }

    [Theory]
    [InlineData("5h[4:7]/7h[4:3],,,,4h[8:9],,,,2h[16:3]", HandSide.Right)]
    [InlineData("4h[4:7]/2h[4:3],,,,5h[8:9],,,,7h[16:3]", HandSide.Left)]
    public void StaggeredHoldsStayOnTheirOwnButtonThroughoutTheCrossing(string notes, HandSide guard)
    {
        var chart = SimaiParser.ParseChart($"(180){{4}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var held = Assert.Single(plan.Strokes, s => s.NoteId == chart.Notes[0].Id);
        var other = Assert.Single(plan.Strokes, s => s.NoteId == chart.Notes[2].Id);
        Assert.Equal(guard, held.Hand);
        Assert.NotEqual(held.Hand, other.Hand);
        Assert.True(held.End > other.Start);
        foreach (var s in new[] { held, other })
        {
            Assert.Equal(InputChannel.Button, s.Channel);
            var contacts = plan.Replay.Events.Where(e => plan.Replay.HandForSource(e.Source) == s.Hand &&
                e.Time >= s.Start && e.Time <= s.End).ToArray();
            Assert.NotEmpty(contacts);
            Assert.All(contacts, e =>
            {
                Assert.Equal(chart.Notes[s.NoteId].StartPosition.ToString(), e.Area);
                Assert.Equal(e.IsDown ? s.Start : s.End, e.Time);
            });
        }
        var motion = new PlayerMotion(plan.Replay);
        for (var t = other.Start + .1; t < held.End - .1; t += PlaybackSession.LogicStep)
            Assert.False(PlayerMotion.Overlap(motion.At(t)));
    }

    [Theory]
    [InlineData("1>4[16:3],8,8<5[16:3],1", "1h[1:1],2,2,2,2,2,2,2,3,3,4,4,5,5", "4,5,6,7", "8<5[16:3],1", HandSide.Left)]
    [InlineData("8<5[16:3],1,1>4[16:3],8", "8h[1:1],7,7,7,7,7,7,7,6,6,5,5,4,4", "5,4,3,2", "1>4[16:3],8", HandSide.Right)]
    public void RepeatedStrikesAndTheEntireSweepStayOnTheMovingHand(
        string lead, string repeated, string sweep, string exit, HandSide guard)
    {
        var chart = SimaiParser.ParseChart($"(105){{4}}{lead},{{16}}{repeated},{{32}}{sweep},{{4}}{exit},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 12, VerificationCandidates = 1 });
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var note = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Hold);
        var held = Assert.Single(plan.Strokes, s => s.NoteId == note.Id);
        Assert.Equal(guard, held.Hand);
        Assert.True(held.End >= note.EndTime - PlaybackSession.LogicStep);
        var taps = plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Tap &&
            chart.Notes[s.NoteId].Time > note.Time && chart.Notes[s.NoteId].Time <= note.EndTime + 1e-7).ToArray();
        Assert.Equal(18, taps.Length);
        Assert.All(taps, s => Assert.NotEqual(guard, s.Hand));
        foreach (var (a, b) in taps[^5..].Zip(taps[^4..]))
        {
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            Assert.NotEmpty(plan.Replay.PoseAt(a.Hand, (a.Start + b.Start) / 2)!.Contacts);
        }
        var motion = new PlayerMotion(plan.Replay);
        Assert.All(taps[..7], s => Assert.False(PlayerMotion.Overlap(motion.At(s.Start))));
    }
}
