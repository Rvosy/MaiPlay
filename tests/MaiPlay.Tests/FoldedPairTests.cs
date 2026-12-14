using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class FoldedPairTests
{
    [Theory]
    [InlineData("2V46[4:1]/6V42[4:1],2V86[4:1]/6V82[4:1],,,2/6")]
    [InlineData("3V57[4:1]/7V53[4:1],3V17[4:1]/7V13[4:1],,,3/7")]
    [InlineData("2V46[4:1]/6V42[4:1],2<4[8:3]/6<4[8:3],,,2/6")]
    [InlineData("7V53[4:1]/3V57[4:1],7>5[8:3]/3>5[8:3],,,7/3")]
    public void OpposingSlidesTurnBackAtTheSharedCornerAndContinueOnTheirOwnSide(string phrase)
    {
        var chart = SimaiParser.ParseChart($"(200){{4}}{phrase},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var lanes = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).GroupBy(s => s.Hand).ToArray();
        Assert.Equal(2, lanes.Length);
        foreach (var lane in lanes)
        {
            var slides = lane.OrderBy(s => s.Start).ToArray();
            Assert.Equal(2, slides.Length);
            var first = chart.Notes[slides[0].NoteId];
            var corner = SlidePath.ButtonPosition(Assert.Single(first.SlidePath!.Segments).Via);
            var start = SlidePath.ButtonPosition(first.StartPosition);
            var turn = plan.Replay.PoseAt(lane.Key, first.SlideStartTime + first.Duration / 2)!;
            Assert.NotEmpty(turn.Contacts);
            Assert.True(turn.Position.DistanceTo(corner) < turn.Position.DistanceTo(start));
            var next = plan.Replay.PoseAt(lane.Key, slides[1].Start)!;
            Assert.NotEmpty(next.Contacts);
            Assert.True(next.Position.DistanceTo(start) < turn.Position.DistanceTo(start));
        }
        var replay = PlanVerification.Replay(chart, new HandReplay(plan.Tracks), default);
        Assert.Equal(chart.Notes.Count, replay.Results.Length);
        Assert.All(replay.Results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
    }
}
