using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PalmAlternationTests
{
    [Theory]
    [InlineData("3,4x,7,6x,3,4x,7,6x,2,3x,8,7x,2,3x,8,7x,1b", HandSide.Right)]
    [InlineData("6,5x,2,3x,6,5x,2,3x,7,6x,1,2x,7,6x,1,2x,8b", HandSide.Left)]
    [InlineData("4,5,3,2,4,5,3,2,5,6,2,1,5,6,2,1,8", HandSide.Left)]
    [InlineData("5,4,6,7,5,4,6,7,4,3,7,8,4,3,7,8,1", HandSide.Right)]
    [InlineData("3,4,7,6,3,4,7,6,1,2,7,6,1,2,7,6,C", HandSide.Right)]
    public void AdjacentPairsUseOneAlternatingPalmPerBeat(string keys, HandSide first)
    {
        var chart = SimaiParser.ParseChart($"(180){{32}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.IsSolved);
        var palms = plan.Strokes.Where(s => s.NoteId < 16).ToArray();
        Assert.Equal(8, palms.Length);
        Assert.Equal(first, palms[0].Hand);
        for (var i = 0; i < palms.Length; i++)
        {
            var action = palms[i];
            Assert.Equal(2 * i, action.NoteId);
            Assert.Equal(InputChannel.Touch, action.Channel);
            if (i > 0) Assert.NotEqual(palms[i - 1].Hand, action.Hand);
            var partner = chart.Notes[action.NoteId + 1];
            var covered = Assert.Single(plan.Diagnostics!.CoveredDemands, c => c.DemandId == partner.Id);
            Assert.Equal(action.NoteId, Assert.Single(covered.ActionDemandIds));
            var atStart = plan.Replay.PoseAt(action.Hand, action.Start)!;
            var pressed = plan.Replay.PoseAt(action.Hand, action.End - PlaybackSession.LogicStep)!;
            Assert.Equal(atStart.Position, pressed.Position);
            Assert.Equal(3, pressed.Contacts.Count);
            Assert.Equal(partner.IsEx ? 3 : 1, atStart.Contacts.Count);
            Assert.Empty(plan.Replay.PoseAt(action.Hand, action.End)!.Contacts);
        }
    }

    [Theory]
    [InlineData("1,2,8,7,1,2,8,7,2,3,7,6,2,3,7,6", "0.0641")]
    [InlineData("8x,7x,1x,2x,8x,7x,1x,2x", "0.0625")]
    public void WiderSpacingAllowsAnOuterSweepForEachPair(string keys, string gap)
    {
        var chart = SimaiParser.ParseChart($"(180){{#{gap}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        var taps = plan.Strokes.OrderBy(s => s.NoteId).ToArray();
        Assert.Equal(chart.Notes.Count, taps.Length);
        for (var i = 0; i < taps.Length; i += 2)
        {
            var a = taps[i];
            var b = taps[i + 1];
            if (i > 0) Assert.NotEqual(taps[i - 1].Hand, a.Hand);
            Assert.Equal(a.Hand, b.Hand);
            Assert.Null(a.SweepFromNoteId);
            Assert.Equal(a.NoteId, b.SweepFromNoteId);
            for (var t = a.Start; t < b.End; t += PlaybackSession.LogicStep)
                Assert.Contains(plan.Replay.PoseAt(a.Hand, t)!.Contacts, c => c.Channel == InputChannel.Button);
        }
    }

    [Theory]
    [InlineData("1,2,1,2,1,2,1,2")]
    [InlineData("1,2,3,4,5,6,7,8")]
    [InlineData("1,2,1,8,1,2,1,8")]
    public void ATrillOrContinuousCircleKeepsItsOwnContacts(string keys)
    {
        var chart = SimaiParser.ParseChart($"(180){{32}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.Equal(chart.Notes.Count, plan.Strokes.Count);
        Assert.Empty(plan.Diagnostics!.CoveredDemands);
    }

    [Theory]
    [InlineData("B2,B3,B4,B5,B6,B7")]
    [InlineData("B7,B6,B5,B4,B3,B2")]
    public void FingersCanJoinAnExistingHoldWithoutReleasingEarlierSensors(string keys)
    {
        var notes = keys.Split(',').Select((key, i) => $"{key}h[4:{6 - i}]");
        var chart = SimaiParser.ParseChart($"(90){{4}}Ch[4:6]/{string.Join(',', notes)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        foreach (var note in chart.Notes)
        {
            var press = Assert.Single(plan.Replay.Events, e => e.Area == note.TouchArea && e.IsDown);
            var release = Assert.Single(plan.Replay.Events, e => e.Area == note.TouchArea && !e.IsDown);
            Assert.Equal(note.Time, press.Time, 6);
            Assert.InRange(note.EndTime - release.Time, -1e-7, .041);
        }
    }
}
