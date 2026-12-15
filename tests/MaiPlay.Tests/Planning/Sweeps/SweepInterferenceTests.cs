using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SweepInterferenceTests
{
    [Fact]
    public void OuterSweepFinishesWhileTheOtherHandCoversTouchesOnTheSlide()
    {
        var chart = SimaiParser.ParseChart("(200){32}1x-5[8:1],,,,,2x,3x,4x,1x/5/B1/C/B5,E", first: 1);
        // 收窄搜索宽度，复现首轮遗漏末键、需要沿外圈补扫的情况。
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 4, VerificationCandidates = 1 });
        PlanAssert.Solved(plan);

        var fourth = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].StartPosition == 4 && s.Channel == InputChannel.Button);
        var fifth = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].StartPosition == 5 && s.Channel == InputChannel.Button);
        Assert.Equal(fourth.NoteId, fifth.SweepFromNoteId);
        Assert.Equal(fourth.Hand, fifth.Hand);
        var slide = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Slide);
        Assert.NotEqual(fifth.Hand, slide.Hand);
        foreach (var touch in chart.Notes.Where(n => n.Kind == NoteKind.Touch))
        {
            Assert.DoesNotContain(plan.Strokes, s => s.NoteId == touch.Id);
            var coverage = Assert.Single(plan.Diagnostics!.CoveredDemands, c => c.DemandId == touch.Id);
            Assert.Equal(slide.NoteId, Assert.Single(coverage.ActionDemandIds));
            Assert.Contains(plan.Replay.Events, e => e.IsDown && e.Channel == InputChannel.Touch && e.Area == touch.TouchArea &&
                plan.Replay.HandForSource(e.Source) == slide.Hand && e.Time >= slide.Start && e.Time <= slide.End);
        }
    }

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

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(0, 102.1518987342308, true)]
    [InlineData(4, 1, true)]
    [InlineData(4, 102.1518987342308, false)]
    [InlineData(3, 1, false)]
    [InlineData(7, 102.1518987342308, true)]
    public void DoubleSweepReleasesTheButtonBeforeTheNextHandsPress(int rotation, double first, bool repeat)
    {
        int Key(int key) => (key - 1 + rotation) % 8 + 1;
        string Pair(int key) => $"{Key(key)}x/{Key(key + 1)}x";
        var text = repeat
            ? $"(155){{16}}{Pair(5)},{{8}}{Pair(5)},{Pair(7)},{Pair(1)},{{16}}{Pair(3)},{{4}}{Key(3)}x/{Key(4)}x-{Key(7)}[8:1],E"
            : $"(158){{8}}{Key(1)}{Key(2)},{Pair(3)},{Pair(5)},{Pair(7)},E";
        var chart = SimaiParser.ParseChart(text, first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(121.2)]
    public void ConvergingDoubleSweepKeepsItsSingleEnding(double first)
    {
        var chart = SimaiParser.ParseChart("(200){#0.025}1b,2b/8b,3b/7b,4b/6b,5b,E", first: first);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
    }

    [Fact]
    public void InterleavedDoubleSweepDoesNotHitTheOtherLanesFutureButtonsEarly()
    {
        var chart = SimaiParser.ParseChart("(100){#0.15}6,6,7/8,1/2,3/4,{#0.075}6,5,6,E", first: 103.05);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
    }

    [Fact]
    public void DoubleSweepAfterWifiCanMergeIntoOneSlideHead()
    {
        var chart = SimaiParser.ParseChart("(200){#0.6}1b$w5[0.3##0.15],{#0.3}8b$w4[0.3##0.15],Cf,{#0.025}1b,2b/8b,3b/7b,4b/6b,5b$>5[0.3##3.2]*<5[0.3##3.2],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
    }

    [Theory]
    [InlineData("1b/8b, 2b/7b, 3b/6b, 4b/5b")]
    [InlineData("4b/5b, 3b/6b, 2b/7b, 1b/8b")]
    public void FastDoubleSweepUsesTheJudgementWindowWithoutExceedingSpeedLimit(string notes)
    {
        var chart = SimaiParser.ParseChart("(200){#0.01875}" + notes + ",E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.Equal(8, plan.Strokes.Count);
        foreach (var pair in plan.Strokes.GroupBy(s => chart.Notes[s.NoteId].Time))
            Assert.Equal(2, pair.Select(s => s.Hand).Distinct().Count());
    }
}
