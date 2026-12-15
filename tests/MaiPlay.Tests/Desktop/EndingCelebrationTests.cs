using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Trait("Category", "Desktop")]
public sealed class EndingCelebrationTests
{
    private const string Sweep = "(177.6){48}2/6,3/7,4/8,";

    [Theory]
    [InlineData(48, InputChannel.Touch)]
    [InlineData(32, InputChannel.Button)]
    public void ThreeIndependentPressesKeepTheHoldAndAllOriginalJudgements(int division, InputChannel channel)
    {
        var sweep = $"(177.6){{{division}}}2/6,3/7,4/8,";
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(sweep + "{#2.54}1h[#2.54]/5,3,E", first: 1.003));
        var hold = plan.Strokes.Single(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        Assert.Equal(channel, hold.Channel);
        var action = Assert.IsType<EndingCelebration>(EndingCelebration.Create(plan, default));
        var replay = action.Replay;
        Assert.Same(plan.Replay.TrackFor(HandSide.Left), replay.TrackFor(HandSide.Left));
        Assert.Equal(hold.Start + .5, action.Start, 8);
        var added = SeekTimeline.ContactSpans(replay).Except(SeekTimeline.ContactSpans(plan.Replay)).ToArray();
        Assert.Equal(3, added.Length);
        Assert.Equal(action.Beats, added);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, replay.Events);
        var buttons = new ButtonMotion(replay.Events);
        session.Seek(action.Start - .05);
        var completed = session.Completed;
        for (var i = 0; i < 3; i++)
        {
            var t = action.Start + i * .15;
            session.Seek(t + .02);
            Assert.Equal(channel == InputChannel.Button ? new[] { 1, 3 } : [3], Enumerable.Range(1, 8).Where(session.Inputs.IsButtonOn));
            Assert.Equal(channel == InputChannel.Touch, session.Inputs.IsSensorOn("A1"));
            Assert.True(buttons.At(2, t + .03) > .8);
            session.Seek(t + .1);
            Assert.True(channel == InputChannel.Button ? session.Inputs.IsButtonOn(1) : session.Inputs.IsSensorOn("A1"));
            Assert.False(session.Inputs.IsButtonOn(3));
            Assert.True(buttons.At(2, t + .1) < .1);
            Assert.Equal(completed, session.Completed);
        }
        session.Seek(action.Start + .02);
        Assert.True(session.Inputs.IsButtonOn(3));
        Assert.Equal(plan.Results.ToArray(), PlanVerification.Replay(plan.Chart, replay, default).Results.ToArray());
    }

    [Theory]
    [InlineData("(120){#2.54}1h[#2.54]/5,3,E")]
    [InlineData(Sweep + "{#.3}1h[#2.54]/5,3,E")]
    [InlineData(Sweep + "{#.7}1h[#.7]/5,3,E")]
    [InlineData(Sweep + "{#2.54}1h[#2.54]/5,3/7,E")]
    public void SkipsOrdinaryHoldsBusyHandsShortHoldsAndComplexEndings(string chart)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart(chart, first: 1.003));
        Assert.True(plan.IsSolved);
        Assert.Null(EndingCelebration.Create(plan, default));
    }
}
