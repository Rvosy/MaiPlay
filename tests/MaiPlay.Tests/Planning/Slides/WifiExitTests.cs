using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class WifiExitTests
{
    [Theory]
    [InlineData("(257){8}6,5/7,4/8,{4}1bw5[8:1],1b,{8}3/7,3/7,2/6,2/6,E", 1.988326848)]
    [InlineData("(242){4}1w5[8:1],1x,3b/7h[8:1],4,E", 1.644628099)]
    [InlineData("(264){4}8w4[8:1],8,2/6,8,E", 1.772727273)]
    [InlineData("(256){4}1w5[8:1],1,3b/7b,2,E", 1.03125)]
    [InlineData("(264){4}1w5[8:1],1,2/7,1,E", 1.409090909)]
    public void PullAfterRestrikeLeavesBothHandsFreeToHitTheNextChord(string source, double offset)
    {
        var chart = SimaiParser.ParseChart(source, first: offset);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var wifi = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var restrike = plan.Strokes.Single(s => Math.Abs(chart.Notes[s.NoteId].Time - wifi.SlideStartTime) < 1e-8);
        var pull = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        Assert.Equal(2, pull.Length);
        Assert.NotEqual(pull[0].Hand, pull[1].Hand);
        Assert.True(restrike.End < pull[0].Start);
        Assert.Equal(pull[0].Start, pull[1].Start);
        Assert.Equal(pull[0].End, pull[1].End);

        var next = chart.Notes.Where(n => n.Time > wifi.SlideStartTime + 1e-8).Take(2).ToArray();
        var chord = plan.Strokes.Where(s => next.Any(n => n.Id == s.NoteId)).ToArray();
        Assert.Equal(2, chord.Length);
        Assert.NotEqual(chord[0].Hand, chord[1].Hand);
        Assert.All(chord, s =>
        {
            Assert.Equal(InputChannel.Button, s.Channel);
            Assert.True(pull[0].End < s.Start);
        });
        var local = pull.Select(s => new HandTrack(s.Hand,
            plan.Replay.TrackFor(s.Hand)!.Frames.Where(f => f.Time >= s.Start && f.Time <= s.End).ToArray())).ToArray();
        var probe = new DemandCoverageProbe(chart);
        Assert.True(probe.IsCovered(wifi, local));
        Assert.All(local, t =>
        {
            Assert.False(probe.IsCovered(wifi, [t]));
            Assert.Empty(t.Frames[^1].Contacts);
        });
        var deadline = PlannerTimingFeedback.LastTickBeforeEarlyWindow(next[0].Time);
        Assert.DoesNotContain(new HandReplay(local).Events, e => e.IsDown && e.Time > deadline &&
            next.Any(n => e.Area == $"A{n.StartPosition}"));
    }

    [Fact]
    public void ReleasesBothPalmsWhenOnlyOneHandHasAnImmediateExit()
    {
        var chart = SimaiParser.ParseChart("(257){4}1w5[8:1],1,8w4[8:1],8,{8}2,1,8,3/7,E", first: 1.07003891);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var wifi = chart.Notes.Single(n => n.Kind == NoteKind.Slide && n.StartPosition == 8);
        var pull = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        var next = plan.Strokes.Single(s => chart.Notes[s.NoteId].StartPosition == 2);
        Assert.Equal(2, pull.Length);
        Assert.Equal(InputChannel.Button, next.Channel);
        Assert.All(pull, s => Assert.True(s.End < next.Start));
    }

    [Fact]
    public void KeepsSolvedWifiWhenBothKeysAlreadyHaveIndependentStrokes()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(200){4}2w6[8:1],2,4/8,1,E", first: 1.003));
        Assert.True(plan.IsSolved);
        Assert.DoesNotContain("wifi-exit", plan.Diagnostics!.TechniqueUsage.Keys);
    }
}
