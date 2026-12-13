using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class AnchoredTouchTests
{
    [Theory]
    [InlineData("B1,B8,B2,B7,B3,B6")]
    [InlineData("B5,B5,B6,B6,B7,B7")]
    [InlineData("B1,,B3/B4,,B5/B6/E6")]
    public void HoldsStayDownWhileThePalmRollsToNearbySensors(string touches)
    {
        var chart = SimaiParser.ParseChart($"(190){{4}}1h[4:12]/Ch[4:12],,,{touches},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Source} {e.Grade}")));
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        var button = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        Assert.NotEqual(button.Hand, hold.Hand);
        var track = plan.Replay.TrackFor(hold.Hand)!;
        var local = new HandReplay([track]);
        var centre = local.Events.Where(e => e.Area == "C").ToArray();
        Assert.Equal(2, centre.Length);
        Assert.Equal(hold.Start, centre[0].Time, 8);
        Assert.Equal(hold.End, centre[1].Time, 8);
        foreach (var frame in track.Frames.Where(f => f.Time >= hold.Start && f.Time < hold.End))
        {
            var contact = Assert.Single(frame.Contacts);
            Assert.Equal(ContactTrajectoryCompiler.PalmRadius, contact.Radius);
        }

        foreach (var note in chart.Notes.Where(n => n.Kind == NoteKind.Touch))
        {
            Assert.Contains(local.Events, e => e.IsDown && e.Area == note.TouchArea &&
                Math.Abs(e.Time - note.Time) <= HeadJudgements.EarlyInputWindow);
            Assert.Contains(plan.Diagnostics!.CoveredDemands, c => c.DemandId == note.Id &&
                c.ActionDemandIds.SequenceEqual([hold.NoteId]));
        }
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics!.TechniqueUsage.Values.Sum());
    }

    [Fact]
    public void ARemoteTouchCannotBeReachedByExpandingThePalm()
    {
        var chart = SimaiParser.ParseChart("(190){4}1h[4:16]/Ch[4:16],,,,B8,,A5,,B6,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        var gap = Assert.Single(plan.Gaps);
        Assert.Equal("A5", chart.Notes[gap.NoteId].TouchArea);
        Assert.All(plan.Results.Where(e => e.Note.Id != gap.NoteId), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
    }
}
