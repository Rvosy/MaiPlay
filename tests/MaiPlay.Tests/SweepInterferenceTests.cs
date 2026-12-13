using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepInterferenceTests
{
    [Theory]
    [InlineData("(176){16}4,2,8,1,7,5,6")]
    [InlineData("(176){16}5,3,1,2,8,6,7")]
    [InlineData("(208){16}8,2,4,3,5,7,6")]
    [InlineData("(176){16}5,3,1,2,8,6,7h[#0.2]")]
    [InlineData("(176){16}5,3,1,2x,8,6,7x")]
    public void ConsecutiveStairsKeepBothSkippedButtonsForTheirOwnBeats(string notes)
    {
        var chart = SimaiParser.ParseChart(notes + ",E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        // 每段最后两键中间隔着下一拍。即使 EX 能拿满分，也不能由扫过的手抢先按下。
        foreach (var target in new[] { chart.Notes[3], chart.Notes[6] })
        {
            var stroke = Assert.Single(plan.Strokes, s => s.NoteId == target.Id);
            var area = target.StartPosition.ToString();
            var safe = PlannerTimingFeedback.LastTickBeforeEarlyWindow(target.Time);
            var down = plan.Replay.Events.First(e => e.Channel == InputChannel.Button && e.IsDown &&
                e.Area == area && e.Time > safe);
            Assert.Equal(stroke.Start, down.Time, 8);
            Assert.Equal(stroke.Hand, plan.Replay.HandForSource(down.Source));
        }
    }

    [Theory]
    [InlineData("1,3,5,7,6")]
    [InlineData("8,6,4,2,3")]
    public void ArcMayFinishInsideTheWindowIfItPassedTheButtonBeforehand(string notes)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.105}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var end = Assert.Single(plan.Strokes, s => s.NoteId == chart.Notes[3].Id);
        Assert.Equal(chart.Notes[2].Id, end.SweepFromNoteId);
        var target = chart.Notes[^1];
        var safe = PlannerTimingFeedback.LastTickBeforeEarlyWindow(target.Time);
        var down = plan.Replay.Events.First(e => e.Channel == InputChannel.Button && e.IsDown &&
            e.Area == target.StartPosition.ToString());
        Assert.True(down.Time <= safe && safe < end.Start);
    }
}
