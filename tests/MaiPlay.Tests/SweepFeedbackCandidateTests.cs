using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepFeedbackCandidateTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(69.253731343282, false)]
    [InlineData(1, true)]
    [InlineData(69.253731343282, true)]
    public void MaskedSweepRepairDoesNotDiscardSuccessfulEarlyContactRepair(double first, bool accelerate)
    {
        var tail = accelerate ? "{48}1,2,3,4,5,6,,8,1,2,3,4,5," : "";
        var chart = SimaiParser.ParseChart(
            "(201){8}1/7h[1:1],1,1,1,{32}1,2,3,4,5,6,,8," + tail + "{#1}," +
            "(100){#0.15}6,6,7/8,1/2,3/4,{#0.075}6,5,6,E", first: first);
        var plan = HumanPlanner.Plan(chart);
        var hold = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Hold);
        var laterNotes = chart.Notes.TakeLast(11).Select(n => n.Id).ToHashSet();
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(plan.Results, e => e.Note.Id == hold.Id).Grade);
        Assert.All(plan.Results.Where(e => laterNotes.Contains(e.Note.Id)), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));

        var firstEight = chart.Notes.First(n => n.Kind == NoteKind.Tap && n.StartPosition == 8 && n.Time < hold.EndTime);
        var precedingSix = chart.Notes.Last(n => n.Kind == NoteKind.Tap && n.StartPosition == 6 && n.Time < firstEight.Time);
        var sixStroke = Assert.Single(plan.Strokes, s => s.NoteId == precedingSix.Id);
        var eightStroke = Assert.Single(plan.Strokes, s => s.NoteId == firstEight.Id);
        var holdStroke = Assert.Single(plan.Strokes, s => s.NoteId == hold.Id);
        Assert.Equal(sixStroke.Hand, eightStroke.Hand);
        Assert.NotEqual(holdStroke.Hand, eightStroke.Hand);
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(plan.Results, e => e.Note.Id == firstEight.Id).Grade);
        var frames = plan.Tracks.Single(t => t.Hand == eightStroke.Hand).Frames;
        if (accelerate)
        {
            Assert.True(plan.IsSolved);
            Assert.Equal(sixStroke.NoteId, eightStroke.SweepFromNoteId);
            Assert.All(frames.Where(f => f.Time >= sixStroke.Start && f.Time <= eightStroke.Start),
                f => Assert.Contains(f.Contacts, c => c.Channel == InputChannel.Touch));
        }
        else
        {
            // 离屏段可以带加减速采样，整段不能重新按下。
            var flight = frames.Where(f => f.Time >= sixStroke.End && f.Time < eightStroke.Start).ToArray();
            Assert.NotEmpty(flight);
            Assert.True(eightStroke.Start - flight[0].Time > PlaybackSession.LogicStep);
            Assert.All(flight, f => Assert.Empty(f.Contacts));
        }
        for (var time = sixStroke.Start; time <= eightStroke.Start; time += PlaybackSession.LogicStep)
        {
            var pose = plan.Replay.PoseAt(holdStroke.Hand, time)!;
            Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Button && ContactMapper.AreasAt(c.Channel,
                new(pose.Position.X + c.Offset.X, pose.Position.Y + c.Offset.Y), c.Radius).Contains(hold.StartPosition.ToString()));
        }

        var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(plan.Tracks).Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(plan.Results.OrderBy(e => e.Note.Id), results.OrderBy(e => e.Note.Id));
        var movement = new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes);
        Assert.Equal(0, movement.SpeedLimitViolations);
        Assert.Equal(0, movement.Collisions.Count);
    }
}
