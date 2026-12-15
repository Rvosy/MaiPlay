using MaiPlay.Core;
using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Tests;

public sealed class AlternativeContactTests
{
    [Theory]
    [InlineData(1, 2, 5)]
    [InlineData(4, 5, 8)]
    [InlineData(8, 1, 4)]
    [InlineData(7, 6, 3)]
    public void AdjacentPairCanUseOnePalmWhenTheOtherHandMustHold(int a, int b, int held)
    {
        var plan = Solve($"(120){{4}}{held}h[2:1],{a}/{b},E");
        Assert.True(plan.IsSolved);
        var hold = plan.Strokes.Single(s => plan.Chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        var strike = Assert.Single(plan.Strokes, s => s.NoteId != hold.NoteId);
        Assert.NotEqual(hold.Hand, strike.Hand);
        Assert.True(hold.Start < strike.Start && strike.End < hold.End);
        var pose = plan.Replay.PoseAt(strike.Hand, strike.Start)!;
        Assert.True(pose.Contacts.Count is 1 or 2);
        Assert.All(pose.Contacts, c => Assert.True(c.Radius <= PalmRadius));
        var covered = Assert.Single(plan.Diagnostics!.CoveredDemands);
        Assert.Equal(strike.NoteId, Assert.Single(covered.ActionDemandIds));
        Assert.NotEqual(strike.NoteId, covered.DemandId);
        var solo = new HandReplay([plan.Replay.TrackFor(strike.Hand)!]);
        Assert.All(PlanVerification.Replay(plan.Chart, solo, default).Results.Where(e => e.Note.Kind == NoteKind.Tap),
            e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
    }

    [Theory]
    [InlineData("1/A2")]
    [InlineData("A1/1")]
    [InlineData("8/A1")]
    public void PinchProducesBothChannelsFromOnePhysicalHand(string chord)
    {
        var plan = Solve($"(150){{4}}5h[2:1],{chord},E");
        Assert.True(plan.IsSolved);
        Assert.Equal(1, plan.Diagnostics!.TechniqueUsage["pinch"]);
        var inputs = plan.Replay.Events.Where(e => e.IsDown && e.Area != "5").ToArray();
        Assert.Single(inputs.Select(e => plan.Replay.HandForSource(e.Source)).Distinct());
        Assert.Single(inputs.Select(e => e.Time).Distinct());
        Assert.Contains(inputs, e => e.Channel == InputChannel.Button);
        Assert.Contains(inputs, e => e.Channel == InputChannel.Touch);
    }

    [Fact]
    public void NoPinchForRemoteKeysOrWhenTwoOrdinaryButtonStrikesWork()
    {
        var impossible = Solve("(120){4}5h[2:1],1/3,E");
        Assert.False(impossible.IsSolved);
        Assert.Empty(SharedStrikes(impossible.Chart.Notes[1], impossible.Chart.Notes[2]));
        var free = Solve("(120)8/1,E");
        Assert.True(free.IsSolved);
        Assert.Equal(2, free.Strokes.Select(s => s.Hand).Distinct().Count());
        Assert.All(free.Strokes, s => Assert.Equal(InputChannel.Button, s.Channel));
    }

    [Theory]
    [InlineData("(147){16}1<1[2:1],8<8[2:1],7<7[2:1],6>6[2:1],5>5[2:1],E")]
    [InlineData("(175){16}8>8[2:1],1>1[2:1],2>2[2:1],3<3[2:1],4<4[2:1],E")]
    public void PhaseAlignedOverlappingLoopsCanUseOneContinuousSweep(string source)
    {
        var plan = Solve(source);
        Assert.True(plan.IsSolved);
        var path = Assert.Single(plan.Strokes, s => s.Technique == HandTechnique.Slide);
        Assert.Equal(4, plan.Diagnostics!.CoveredDemands.Count);
        Assert.All(plan.Diagnostics.CoveredDemands, d => Assert.Contains(path.NoteId, d.ActionDemandIds));
        Assert.Equal(1, plan.Diagnostics.TechniqueUsage["shared-path"]);
        var frames = plan.Replay.TrackFor(path.Hand)!.Frames.Where(f => f.Time >= path.Start && f.Time < path.End);
        Assert.All(frames, f => Assert.NotEmpty(f.Contacts));
    }

    [Fact]
    public void DifferentDirectionAtTheSamePositionsDoesNotFormASharedPath()
    {
        var plan = Solve("(147){16}1<1[2:1],8>8[2:1],E");
        Assert.DoesNotContain("shared-path", plan.Diagnostics!.TechniqueUsage.Keys);
    }

    [Theory]
    [InlineData("1-3", "A2", "B2", "A3")]
    [InlineData("8-2", "A1", "B1", "A2")]
    public void ShortSlideMaySkipTheHeadButMustTouchTheMiddleAndEnd(string source, string a, string b, string end)
    {
        var chart = SimaiParser.ParseChart($"(160){source}[4:1],E", first: 1);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var frames = Assert.Single(SkipAreaFrames(slide));
        var replay = new HandReplay([new(HandSide.Left, frames)]);
        Assert.DoesNotContain(replay.Events, e => e.Area == "A" + slide.StartPosition);
        Assert.Contains(replay.Events, e => e.IsDown && (e.Area == a || e.Area == b));
        Assert.Contains(replay.Events, e => e.IsDown && e.Area == end);
        var probe = new DemandCoverageProbe(chart);
        Assert.True(probe.IsCoveredByInputs(slide, replay.Events));
        Assert.False(probe.IsCoveredByInputs(slide, replay.Events.Where(e => e.Area == end)));
    }

    [Theory]
    [InlineData("4V62[6:1]/8V26[6:1],3/7,2/6,1/5,4/8")]
    [InlineData("8V26[6:1]/4V62[6:1],7/3,6/2,5/1,8/4")]
    public void MirroredTurnsMeetAfterTheMidpoint(string source)
    {
        var plan = Solve($"(147){{16}}{source},E");
        Assert.True(plan.IsSolved);
        var slides = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        Assert.Equal(2, slides.Length);
        Assert.NotEqual(slides[0].Hand, slides[1].Hand);
        Assert.True(slides.Max(s => s.Start) < slides.Min(s => s.End));
    }

    private static HandPlan Solve(string source) =>
        HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1.003));
}
