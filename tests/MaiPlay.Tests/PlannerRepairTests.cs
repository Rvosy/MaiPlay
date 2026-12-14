using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class PlannerRepairTests
{
    [Theory]
    [InlineData(1, 4, 0)]
    [InlineData(8, 5, .002)]
    [InlineData(4, 8, .003)]
    public void MissingLineCanFitBetweenTwoExistingButtonStrokes(int from, int to, double phase)
    {
        var chart = SimaiParser.ParseChart($"(180){{#0.3}}{from}-{to}[0.3##0.15],{from},{to},E", first: 1 + phase);
        var line = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Slide);
        var buttons = chart.Notes.Where(n => n.Kind == NoteKind.Tap).ToArray();
        var strokes = buttons.Select(n => new PlannedStroke(n.Id, HandSide.Right, n.Time, n.Time + Pulse,
            InputChannel.Button)).ToArray();
        var frames = buttons.SelectMany(n =>
        {
            var point = SlidePath.ButtonPosition(n.StartPosition, CabinetGeometry.ButtonRadius);
            return ContactFrames([new(n.Time, point), new(n.Time + Pulse, point)], InputChannel.Button, 0);
        }).ToArray();
        HandTrack[] tracks = [new(HandSide.Right, frames)];
        var model = new HumanMotionModel();
        var replay = new HandReplay(tracks);
        var (events, achievement, dx) = PlanVerification.Replay(chart, replay, default);
        var plan = new HandPlan(chart, tracks, replay, strokes, events, achievement, dx,
            [new(line.Id, line.SlideStartTime, line.EndTime, "缺滑轨")])
        {
            Diagnostics = new(model.Analyze(tracks, strokes), 0, [], new Dictionary<string, int> { ["free"] = strokes.Length })
        };
        Assert.Equal(line.Id, Assert.Single(plan.Errors).Note.Id);
        var result = SlideRecovery.Improve(plan, model, default);
        var added = Assert.Single(result.Strokes, s => s.NoteId == line.Id);
        Assert.True(added.Start > strokes[1].End && added.End < strokes[2].Start);
        Assert.Equal(line.SlidePath!.PointAt(1), result.Replay.PoseAt(added.Hand, added.End)!.Position);
        Assert.All(strokes, strike => Assert.Contains(strike, result.Strokes));
        Verify(result);
    }

    [Fact]
    public void DensePhrasesRemainPlayableAfterRejoiningAndRenumbering()
    {
        var phrase = "(178){32}1/7,2/6,3/5,4,,,,2,,1,,2,,1,,2,,3,,,,,,,";
        var fan = "(257){8}1-3[4:0.5],1-7[4:0.5],1-4[4:0.5],1-6[4:0.5],1-5[8:7],1,,,,,,,,,,,";
        var chart = SimaiParser.ParseChart(string.Concat(Enumerable.Repeat(phrase, 4)) + fan +
            string.Concat(Enumerable.Repeat(phrase, 3)) + "E", first: 1.002);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        Assert.Equal(plan.Strokes.Count, plan.Diagnostics!.TechniqueUsage.Values.Sum());
        foreach (var stroke in plan.Strokes.Where(s => s.SweepFromNoteId.HasValue))
            Assert.Contains(plan.Strokes, s => s.NoteId == stroke.SweepFromNoteId && s.Hand == stroke.Hand && s.Start < stroke.Start);
        foreach (var entry in plan.Diagnostics.CoveredDemands)
            Assert.All(entry.ActionDemandIds, id => Assert.Contains(plan.Strokes, s => s.NoteId == id));
    }

    private static void Verify(HandPlan plan)
    {
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Id} {e.Grade}")));
        var replay = new HandReplay(plan.Tracks);
        var (results, _, _) = PlanVerification.Replay(plan.Chart, replay, default);
        Assert.Equal(plan.Chart.Notes.Count, results.Length);
        Assert.All(results, result => Assert.Equal(AchievementGrade.Perfect, result.Grade));
    }
}
