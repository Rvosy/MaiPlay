using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PalmAlternationTests
{
    [Theory]
    [InlineData("3,3,5,4,8,8,6,7,1,1,3,2,7,7,5,6,4,5,4,5,4,5,4,5", HandSide.Left)]
    [InlineData("6,6,4,5,1,1,3,2,8,8,6,7,2,2,4,3,5,4,5,4,5,4,5,4", HandSide.Right)]
    public void CrossingPalmKeepsTheInsideLaneThroughTheTrill(string keys, HandSide inside)
    {
        var chart = SimaiParser.ParseChart($"(177.6){{32}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.IsSolved);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        for (var i = 0; i < 24; i += 4)
        {
            var outer = strokes[i];
            Assert.NotEqual(inside, outer.Hand);
            Assert.Equal(InputChannel.Button, outer.Channel);
            if (i < 16) Assert.Equal("jack-pinch", outer.Method);
            else
            {
                Assert.Equal(outer.Hand, strokes[i + 1].Hand);
                Assert.Equal(i, strokes[i + 1].SweepFromNoteId);
            }
            var palm = strokes[i + 2];
            Assert.Equal(inside, palm.Hand);
            Assert.Equal(InputChannel.Touch, palm.Channel);
            Assert.False(strokes.ContainsKey(i + 3));
            var pose = plan.Replay.PoseAt(inside, palm.End - PlaybackSession.LogicStep)!;
            var areas = pose.Contacts.SelectMany(c => ContactMapper.AreasAt(c.Channel,
                new(pose.Position.X + c.Offset.X, pose.Position.Y + c.Offset.Y), c.Radius)).ToHashSet();
            Assert.Contains($"A{chart.Notes[i + 2].StartPosition}", areas);
            Assert.Contains($"A{chart.Notes[i + 3].StartPosition}", areas);
        }
    }

    [Theory]
    [InlineData(0.042, 4)]
    [InlineData(0.06, 0)]
    public void OnlySustainedVeryFastTrillsUseInsidePalms(double step, int palms)
    {
        var keys = string.Join(",", Enumerable.Repeat("4,5", 8));
        var chart = SimaiParser.ParseChart(FormattableString.Invariant($"(120){{#{step}}}{keys},E"), first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        HumanHoldSweepTests.Verify(plan);
        Assert.Equal(palms, plan.Strokes.Count(s => s.Method == "palm-pair"));
    }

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
            Assert.InRange(pressed.Position.DistanceTo(default), .8, .87);
            Assert.Equal(3, pressed.Contacts.Count);
            Assert.Equal(partner.IsEx ? 3 : 1, atStart.Contacts.Count);
            Assert.Empty(plan.Replay.PoseAt(action.Hand, action.End)!.Contacts);
        }
    }

    [Theory]
    [InlineData("15.0", 2, 1300, false)]
    [InlineData("14+", 4, 1300, true)]
    [InlineData("", 4, 4500, false)]
    public void PalmPairsDependOnSustainedWorkNotRating(string level, int repeats, double speed, bool allowed)
    {
        var keys = string.Join(',', Enumerable.Repeat("3,4x,7,6x", repeats));
        var chart = SimaiParser.ParseChart($"(150){{32}}{keys},E", first: 1.003, level: level);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions
        {
            MotionModel = new(preferredSpeedMillimetersPerSecond: speed)
        });
        HumanHoldSweepTests.Verify(plan);
        Assert.True(plan.IsSolved);
        Assert.Equal(allowed ? 2 * repeats : 0, plan.Strokes.Count(s => s.Method == "palm-pair"));
        if (!allowed) Assert.Equal(chart.Notes.Count, plan.Strokes.Count);
    }

    [Theory]
    [InlineData("7b,6x,1,2x,7b,6x,2,3x,8b,7x,3,4x,8,7x", "0.056818181818")]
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
            var edges = plan.Replay.Events.Where(e => e.Area == note.TouchArea).ToArray();
            Assert.Equal(note.TouchArea == "C" ? 4 : 2, edges.Length);
            Assert.Equal(note.Time, edges[0].Time, 6);
            Assert.InRange(note.EndTime - edges[^1].Time, -1e-7, .041);
            // 两只手可以交接同一长按，但从首按到末次释放必须一直有有效来源。
            var active = new HashSet<string>();
            foreach (var edge in edges)
            {
                Assert.True(edge.IsDown ? active.Add(edge.Source) : active.Remove(edge.Source));
                if (edge != edges[^1]) Assert.NotEmpty(active);
            }
            Assert.Empty(active);
        }
    }
}
