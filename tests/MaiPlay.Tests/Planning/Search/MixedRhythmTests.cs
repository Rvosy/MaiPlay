using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class MixedRhythmTests
{
    [Theory]
    [InlineData(220, 1.003, "7,4,E2,8,5,E8,4,2", HandSide.Right)]
    [InlineData(200, 1.001, "2,5,E8,1,4,E2,5,7", HandSide.Left)]
    [InlineData(230, 1.004, "6,4,E2,8,5,E7,4,3", HandSide.Right)]
    public void UpperTouchAndOppositeKeyStayOnTheirOwnSides(int bpm, double first, string passage, HandSide upper)
    {
        var plan = Solve(bpm, first, passage);
        var touch = plan.Strokes.Single(s => s.NoteId == 2);
        var button = plan.Strokes.Single(s => s.NoteId == 3);
        Assert.Equal(upper, touch.Hand);
        Assert.NotEqual(upper, button.Hand);
        Assert.Equal(InputChannel.Touch, touch.Channel);
        Assert.Equal(InputChannel.Button, button.Channel);
        // 上一外键到上方 Touch 的换面时间增加，仍要给本手下一拍留出回程。
        var from = plan.Strokes.Single(s => s.NoteId == 1);
        var to = plan.Strokes.Single(s => s.NoteId == 4);
        Assert.Equal(upper, from.Hand);
        Assert.Equal(upper, to.Hand);
        Assert.True(touch.Start > plan.Chart.Notes[2].Time);
        var model = new HumanMotionModel();
        ChartPoint At(PlannedStroke s) => plan.Replay.PoseAt(s.Hand, s.Start)!.Position;
        Assert.True(touch.Start - from.End >= model.ButtonTransferTime(At(from), At(touch)));
        Assert.True(to.Start - touch.End >= model.ButtonTransferTime(At(to), At(touch)));
    }

    [Fact]
    public void HeldHandCannotBeBorrowedForTheTouches()
    {
        var plan = Solve(220, 1.003, "8h[8:10],4,2,E5,3,4,E2,3");
        var hold = plan.Strokes.Single(s => s.NoteId == 0);
        Assert.All(plan.Strokes.Where(s => s.NoteId != 0), s =>
        {
            Assert.True(s.End < hold.End);
            Assert.NotEqual(hold.Hand, s.Hand);
        });
    }

    [Theory]
    [InlineData(220, "2,E6,7,4,E3,1,1,2,3", HandSide.Right)]
    [InlineData(210, "7,E4,2,5,E7,8,8,7,6", HandSide.Left)]
    public void TopRepeatReleasesAndContinuesDownTheSameSide(int bpm, string passage, HandSide hand)
    {
        var plan = Solve(bpm, 1.002, passage);
        var run = plan.Strokes.Where(s => s.NoteId >= 4).ToArray();
        Assert.All(run, s => Assert.Equal(hand, s.Hand));
        foreach (var (a, b) in run.Zip(run.Skip(1)))
        {
            Assert.True(a.End < b.Start);
            Assert.Empty(plan.Replay.PoseAt(hand, a.End)!.Contacts);
        }
    }

    [Theory]
    [InlineData("4,E2,8,5,4")]
    [InlineData("4,E2,8/1,5,E8,4")]
    [InlineData("4,E2,8h[8:1],5,E8,4")]
    [InlineData("4,E2,8,,5,E8,4")]
    [InlineData("4,E2,8,7,6,5,4,E3,2")]
    [InlineData("{16}4,E2,8,5,E8,4")]
    public void IndependentTouchesDoNotLinkAcrossInterruptions(string passage)
    {
        var chart = SimaiParser.ParseChart($"(220){{8}}{passage},E", first: 1.003);
        var links = HandContinuity.Compile(GameplayDemandCompiler.Compile(chart));
        Assert.DoesNotContain(links.Values, link => link.MixedInterval > 0);
    }

    private static HandPlan Solve(int bpm, double first, string passage)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"({bpm}){{8}}{passage},E", first: first));
        Assert.True(plan.IsSolved);
        Assert.Equal(plan.Chart.Notes.Count, plan.Strokes.Count);
        Assert.All(plan.Results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        return plan;
    }
}
