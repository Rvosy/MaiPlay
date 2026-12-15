using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PairedRotationTests
{
    [Theory]
    [InlineData("(162){16}3,7,2,6,1,5,8,4,3h[8:3]/7h[8:3],,,,,,,,{32}3/7,4/8,1/5,2/6,3/7,4/8,1/5,2/6,3b/7b,,,,,,,,7,7", 1.003, 3)]
    [InlineData("(168){16}6,2,7,3,8,4,1,5,6h[8:3]/2h[8:3],,,,,,,,{32}6/2,5/1,4/8,3/7,6/2,5/1,4/8,3/7,6b/2b,,,,,,,,2,2", 1.001, 2)]
    public void AlternatingLeadEntersOppositeHoldsAndOpensMidTurn(string keys, double first, int left)
    {
        var chart = SimaiParser.ParseChart($"{keys},E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var byNote = plan.Strokes.ToDictionary(s => s.NoteId);
        for (var i = 1; i < 8; i++) Assert.NotEqual(byNote[i - 1].Hand, byNote[i].Hand);
        var holds = chart.Notes.Where(n => n.Kind == NoteKind.Hold);
        foreach (var hold in holds)
        {
            var hand = hold.StartPosition == left ? HandSide.Left : HandSide.Right;
            Assert.Equal(hand, byNote[hold.Id].Hand);
            var sweep = plan.Strokes.Where(s => s.NoteId is >= 10 and < 28 && s.Hand == hand).ToArray();
            Assert.Equal(9, sweep.Length);
            Assert.Equal(hold.StartPosition, chart.Notes[sweep[0].NoteId].StartPosition);
            Assert.Null(sweep[0].SweepFromNoteId);
            Assert.Empty(plan.Replay.PoseAt(hand, (hold.EndTime + sweep[0].Start) / 2)!.Contacts);
            foreach (var (a, b) in sweep.Zip(sweep.Skip(1))) Assert.Equal(a.NoteId, b.SweepFromNoteId);
        }
        var motion = PlayerMotion.ForReplay(plan.Replay);
        for (var i = (int)Math.Ceiling(chart.Notes[6].Time * PlaybackSession.LogicHz);
             i < chart.Notes[28].Time * PlaybackSession.LogicHz; i++)
            Assert.False(PlayerMotion.Overlap(motion.At(i * PlaybackSession.LogicStep)));
    }

    [Fact]
    public void AdjacentChordsKeepTheirDirectionThroughTheHold()
    {
        var chart = SimaiParser.ParseChart("(175){8}2/6h[32:1],3/7h[32:1],4/8h[32:1],1h[16:1]/5,2h[8:1]/6h[8:1],," +
            "{32}2/6,1/5,4/8,3/7,2/6,1/5,4/8,3/7,2b/6b,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var left = plan.Strokes.Where(s => s.Hand == HandSide.Left).Select(s => chart.Notes[s.NoteId].StartPosition);
        Assert.Equal([6, 7, 8, 1, 2, 2, 1, 8, 7, 6, 5, 4, 3, 2], left);
    }

    [Fact]
    public void ShortPairsDoNotForceAPreturnedHold()
    {
        var chart = SimaiParser.ParseChart("(162){16}3,7,2,6,1,5,8,4,3h[8:3]/7h[8:3],,,,,,,,{32}3/7,4/8,1/5,2/6,E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.DoesNotContain(plan.Strokes, s => s.Method == "paired-rotation");
    }
}
