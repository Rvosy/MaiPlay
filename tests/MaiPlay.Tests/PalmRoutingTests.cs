using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PalmRoutingTests
{
    [Theory]
    [InlineData("8w4", "A3", "A4", "A5")]
    [InlineData("1w5", "A4", "A5", "A6")]
    public void DownwardWifiTouchesAllThreeRimAreasAtCompletion(string path, params string[] rim)
    {
        var chart = SimaiParser.ParseChart($"(177.6){path}[0.675675675676##1.351351351351],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var finish = plan.Results.Single(r => r.Note.Kind == NoteKind.Slide).Time;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, plan.Replay.Events);
        session.Advance(finish);
        Assert.All(rim, area => Assert.True(session.Inputs.IsSensorOn(area), area));
        AssertAngledPalms(plan, finish);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void ShortWifiReachesAllThreeEndsInEveryDirection(int start)
    {
        var end = (start + 3) % 8 + 1;
        var chart = SimaiParser.ParseChart($"(180){start}w{end}[8:1],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var finish = plan.Results.Single(r => r.Note.Kind == NoteKind.Slide).Time;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(plan.Tracks).Events);
        session.Advance(finish);
        for (var k = -1; k <= 1; k++)
            Assert.True(session.Inputs.IsSensorOn("A" + ((end + k + 7) % 8 + 1)));
    }

    [Fact]
    public void RestrikeBeforeShortWifiStillAllowsThreeEndsAndFollowingHold()
    {
        var chart = SimaiParser.ParseChart("(177.6){4}1bw5b[8:1],1b,3bh[4:1]/7b,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var finish = plan.Results.Single(r => r.Note.Kind == NoteKind.Slide).Time;
        var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(plan.Tracks).Events);
        session.Advance(finish);
        Assert.All(new[] { "A4", "A5", "A6" }, a => Assert.True(session.Inputs.IsSensorOn(a), a));
        AssertAngledPalms(plan, finish);
    }

    [Fact]
    public void WifiBetweenTwoStarHeadsLeavesBothArcsForTheirBeat()
    {
        var chart = SimaiParser.ParseChart("(155){4}8w4[8:1],8b<6[8:1]*>2[8:1],8bw4[8:1],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, string.Join(", ", plan.Errors.Select(e => $"{e.Note.Source} {e.Grade}")));
        var wifi = chart.Notes.First(n => n.Kind == NoteKind.Slide);
        Assert.Equal(2, plan.Strokes.Count(s => s.NoteId == wifi.Id));
        var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(plan.Tracks).Events);
        var hits = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(chart.Notes.Count, hits.Length);
        Assert.All(hits, hit => Assert.Equal(AchievementGrade.Perfect, hit.Grade));
    }

    [Fact]
    public void OpeningArcsPickUpTouchGroupWithoutCrossing()
    {
        var chart = SimaiParser.ParseChart("(177.6){4}1>4[16:1]/8<5[16:1],A1/D1f/A8,7/8,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.DoesNotContain(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        var pair = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).OrderBy(s => s.Hand).ToArray();
        Assert.Equal([8, 1], pair.Select(s => chart.Notes[s.NoteId].StartPosition));
        Assert.Equal(pair[0].Start, pair[1].Start, 7);
        AssertAngledPalms(plan, pair[0].Start);
        foreach (var stroke in pair)
        {
            var start = plan.Replay.PoseAt(stroke.Hand, stroke.Start)!;
            var mid = plan.Replay.PoseAt(stroke.Hand, (stroke.Start + stroke.End) / 2)!;
            Assert.True(mid.Position.Y > start.Position.Y);
            Assert.NotEqual(start.Contacts[1].Offset, mid.Contacts[1].Offset);
        }
    }

    private static void AssertAngledPalms(HandPlan plan, double time)
    {
        var left = plan.Replay.PoseAt(HandSide.Left, time)!;
        var right = plan.Replay.PoseAt(HandSide.Right, time)!;
        Assert.True(left.Position.X < right.Position.X);
        Assert.Contains(left.Contacts, c => c.Offset is { X: > .04, Y: < -.04 });
        Assert.Contains(right.Contacts, c => c.Offset is { X: < -.04, Y: < -.04 });
    }

    [Fact]
    public void TouchClusterAndOppositeButtonStayOnTheirOwnSides()
    {
        var chart = SimaiParser.ParseChart("(177.6){4}Cf/B3/A3/E4/8b,Cf/2b/B6/E6/A6,Cf/B2/A2/E3/7b,1b/Cf/B4/B5/E5,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        foreach (var beat in chart.Notes.GroupBy(n => n.Time).Take(3))
        {
            var strokes = plan.Strokes.Where(s => beat.Any(n => n.Id == s.NoteId)).ToArray();
            var key = Assert.Single(strokes, s => s.Channel == InputChannel.Button);
            var touch = Assert.Single(strokes, s => s.Channel == InputChannel.Touch);
            Assert.Equal(chart.Notes[key.NoteId].StartPosition > 4 ? HandSide.Left : HandSide.Right, key.Hand);
            Assert.NotEqual(key.Hand, touch.Hand);
        }
    }
}
